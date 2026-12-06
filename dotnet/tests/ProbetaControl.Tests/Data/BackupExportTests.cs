using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using MySqlConnector;
using NUnit.Framework;
using ProbetaControl.Data;
using ProbetaControl.Models;
using ProbetaControl.Services;
using ProbetaControl.Tests.Infrastructure;
using ProbetaControl.ViewModels.Infrastructure;
using ProbetaControl.ViewModels.Settings;

namespace ProbetaControl.Tests.Data
{
    /// <summary>
    /// "Copia de seguridad…": the export, read with the app's account, rebuilds the same database when loaded into an
    /// empty one (tables, rows, AUTO_INCREMENT, the stored procedure), and refuses a database that has tables.
    /// </summary>
    public class BackupExportTests : ServiceFixture
    {
        public BackupExportTests(TestServer server)
            : base(server)
        {
        }

        private static string TempPath(string fileName)
        {
            var folder = Path.Combine(Path.GetTempPath(), "ProbetaControl.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return Path.Combine(folder, fileName);
        }

        private static string ReadExport(string zipPath)
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            using (var reader = new StreamReader(zip.Entries.Single().Open(), Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        /// <summary>
        /// Loads an export as the mysql client would: DELIMITER blocks (the stored procedures) one by one, the rest as
        /// multi-statement commands.
        /// </summary>
        private static async Task LoadAsync(string connectionString, string sql)
        {
            var builder = new MySqlConnectionStringBuilder(connectionString) { AllowUserVariables = true };
            using (var connection = new MySqlConnection(builder.ConnectionString))
            {
                await connection.OpenAsync();
                var plain = new StringBuilder();
                StringBuilder block = null;
                foreach (var line in sql.Split('\n'))
                {
                    if (line == "DELIMITER ;;")
                    {
                        await RunAsync(connection, plain.ToString());
                        plain.Clear();
                        block = new StringBuilder();
                    }
                    else if (line == "DELIMITER ;")
                    {
                        await RunAsync(connection, block.ToString().TrimEnd().TrimEnd(';'));
                        block = null;
                    }
                    else
                    {
                        (block ?? plain).Append(line).Append('\n');
                    }
                }

                await RunAsync(connection, plain.ToString());
            }
        }

        private static async Task RunAsync(MySqlConnection connection, string sql)
        {
            if (string.IsNullOrWhiteSpace(sql))
            {
                return;
            }

            using (var command = new MySqlCommand(sql, connection) { CommandTimeout = 120 })
            {
                await command.ExecuteNonQueryAsync();
            }
        }

        private async Task<int> AddPhotoAsync(int specimenId, string bytesSql)
        {
            using (var connection = await OpenAsAdminAsync())
            {
                return await connection.ExecuteScalarAsync<int>(
                    $"INSERT INTO SpecimenPhotos (SpecimenId, Photo, WidthPx, HeightPx, CreatedBy) VALUES (@specimenId, {bytesSql}, 10, 10, @admin); " +
                    "SELECT LAST_INSERT_ID();", new { specimenId, admin = Admin.Id });
            }
        }

        private static async Task<Dictionary<string, (long Checksum, long? AutoIncrement)>> FingerprintAsync(string connectionString, string database)
        {
            var result = new Dictionary<string, (long, long?)>();
            using (var connection = new MySqlConnection(connectionString))
            {
                await connection.OpenAsync();
                await connection.ExecuteAsync("SET SESSION information_schema_stats_expiry = 0");
                var tables = await connection.QueryAsync<(string Name, long? AutoIncrement)>(
                    "SELECT TABLE_NAME, AUTO_INCREMENT FROM information_schema.TABLES WHERE TABLE_SCHEMA = @database AND TABLE_TYPE = 'BASE TABLE'",
                    new { database });
                foreach (var (name, autoIncrement) in tables)
                {
                    var checksum = await connection.QuerySingleAsync<(string Table, long? Checksum)>($"CHECKSUM TABLE `{database}`.`{name}`");
                    result[name] = (checksum.Checksum ?? -1, autoIncrement);
                }
            }

            return result;
        }

        [Test]
        public async Task Export_loaded_into_an_empty_database_gives_the_same_database()
        {
            var test = await NewTestAsync();
            await NewClientAsync("Ñandú 'comillas' \\ barra \"dobles\" 😀 " + Guid.NewGuid().ToString("N").Substring(0, 6));
            var specimen = NewSpecimen(test.Id, Today.AddDays(-7), 7, load: 40.25m);
            await Services.Specimens.SaveAsync(specimen, testUnlocked: true);
            var photoId = await AddPhotoAsync(specimen.Id, "X'00275C0A0D1A22FF'");
            await AddPhotoAsync(specimen.Id, "RANDOM_BYTES(1024)");
            // A counter ahead of the rows (numbers handed out, e.g. by an import) must survive.
            using (var connection = await OpenAsAdminAsync())
            {
                await connection.ExecuteAsync("ALTER TABLE Clients AUTO_INCREMENT = 5000");
            }

            var file = TempPath("copia.sql.zip");
            var result = await Services.BackupExport.ExportAsync(file, null, CancellationToken.None);
            Assert.That(result.Path, Is.EqualTo(file));
            Assert.That(File.Exists(file + ".parcial"), Is.False);
            var sql = ReadExport(file);
            Assert.That(sql.TrimEnd(), Does.EndWith(DatabaseExporter.EndMarker));
            Assert.That(sql, Does.Contain("CREATE PROCEDURE DeleteSpecimenPhoto"));

            var target = await ThrowawayDatabase.CreateAsync(Server, TestSettings.Current, migrate: false);
            try
            {
                await LoadAsync(target.AdminConnectionString, sql);

                var source = await FingerprintAsync(Database.AdminConnectionString, Database.Name);
                var copy = await FingerprintAsync(target.AdminConnectionString, target.Name);
                Assert.That(copy.Keys, Is.EquivalentTo(source.Keys), "same tables");
                // Table names come back lower case from a Windows server (lower_case_table_names = 1).
                foreach (var table in source.Keys.Where(t => !t.Equals("BackupLog", StringComparison.OrdinalIgnoreCase)))
                {
                    Assert.That(copy[table].Checksum, Is.EqualTo(source[table].Checksum), table + ": same rows");
                    Assert.That(copy[table].AutoIncrement, Is.EqualTo(source[table].AutoIncrement), table + ": same AUTO_INCREMENT");
                }

                long sourceHistory;
                using (var connection = await OpenAsAdminAsync())
                {
                    sourceHistory = await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM BackupLog");
                }

                using (var connection = new MySqlConnection(target.AdminConnectionString))
                {
                    await connection.OpenAsync();
                    Assert.That(await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM BackupLog"), Is.EqualTo(sourceHistory - 1),
                        "the export's own row is written after the copy");

                    // The stored procedure works in the copy.
                    await connection.ExecuteAsync("CALL DeleteSpecimenPhoto(@photoId, @admin, 'TEST-PC')", new { photoId, admin = Admin.Id });
                    Assert.That(await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM SpecimenPhotos WHERE Id = @photoId", new { photoId }), Is.EqualTo(0));
                }
            }
            finally
            {
                await target.DropAsync();
            }

            var history = await Services.Backups.GetHistoryAsync();
            var row = history.First();
            Assert.That(row.Kind, Is.EqualTo(BackupKinds.Export));
            Assert.That(row.Status, Is.EqualTo(BackupStatuses.Ok));
            Assert.That(row.MachineName, Is.EqualTo("TEST-PC"));
            Assert.That(row.SizeBytes, Is.EqualTo(new FileInfo(file).Length));
            Assert.That(row.Details, Does.StartWith("copia.sql.zip (").And.Contain(", por admin: 13 tablas, ").And.Contain(" 1 probeta, 2 fotos, "), "singular and plural");
        }

        [Test]
        public async Task Export_refuses_to_load_into_a_database_with_tables()
        {
            var file = TempPath("copia.sql.zip");
            await Services.BackupExport.ExportAsync(file, null, CancellationToken.None);
            var sql = ReadExport(file);
            var clientsBefore = await CountClientsAsync();

            var ex = Assert.ThrowsAsync<MySqlException>(() => LoadAsync(Database.AdminConnectionString, sql));

            Assert.That(ex.Number, Is.EqualTo(1242), "Subquery returns more than 1 row");
            Assert.That(await CountClientsAsync(), Is.EqualTo(clientsBefore), "nothing changed");
        }

        private async Task<long> CountClientsAsync()
        {
            using (var connection = await OpenAsAdminAsync())
            {
                return await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM Clients");
            }
        }

        [Test]
        public async Task Section_saves_where_chosen_and_shows_it_in_the_history()
        {
            var dialogs = new ScriptedDialogs();
            var section = new SettingsPageViewModel(Services, dialogs, () => { }).Find<BackupsSectionViewModel>();
            var chosen = TempPath("copia lunes");
            var exportsBefore = (await Services.Backups.GetHistoryAsync()).Count(r => r.Kind == BackupKinds.Export);
            dialogs.AnswerFile(chosen);

            await ((AsyncRelayCommand)section.ExportCommand).ExecuteAsync();

            Assert.That(dialogs.SuggestedFileNames.Single(), Does.Match(@"^probeta_test_\w+-\d{4}-\d{2}-\d{2}_\d{4}\.sql\.zip$"));
            Assert.That(File.Exists(chosen + ".zip"), Is.True, "\".zip\" added");
            using (var zip = ZipFile.OpenRead(chosen + ".zip"))
            {
                Assert.That(zip.Entries.Single().Name, Is.EqualTo("copia lunes.sql"));
            }

            Assert.That(section.MessageKind, Is.EqualTo(MessageKind.Success));
            Assert.That(section.Message, Does.StartWith("Copia guardada: copia lunes.zip ("));
            Assert.That(section.Rows.First().KindText, Is.EqualTo("Copia desde el programa"));
            Assert.That(section.IsExporting, Is.False);

            // Cancelled "save as": nothing happens.
            dialogs.AnswerFile(null);
            await ((AsyncRelayCommand)section.ExportCommand).ExecuteAsync();
            Assert.That((await Services.Backups.GetHistoryAsync()).Count(r => r.Kind == BackupKinds.Export), Is.EqualTo(exportsBefore + 1));
        }

        [Test]
        public async Task A_cancelled_export_leaves_no_file_and_no_history_row()
        {
            var file = TempPath("cancelada.sql.zip");
            using (var cancellation = new CancellationTokenSource())
            {
                cancellation.Cancel();
                Assert.CatchAsync<OperationCanceledException>(() => Services.BackupExport.ExportAsync(file, null, cancellation.Token));
            }

            Assert.That(Directory.GetFiles(Path.GetDirectoryName(file)), Is.Empty);
            Assert.That((await Services.Backups.GetHistoryAsync()).Any(r => r.Details != null && r.Details.Contains("cancelada")), Is.False);
        }

        [Test]
        public async Task Only_administrators_export()
        {
            await SignInNewOperatorAsync();
            var ex = Assert.ThrowsAsync<AccessDeniedException>(() => Services.BackupExport.ExportAsync(TempPath("x.sql.zip"), null, CancellationToken.None));
            Assert.That(ex.Message, Is.EqualTo(BackupExportService.AdminOnly));
        }

        [Test]
        public void Values_are_written_as_MySQL_literals()
        {
            string Literal(object value, string type = "varchar")
            {
                var sql = new StringBuilder();
                DatabaseExporter.AppendValue(sql, value, type);
                return sql.ToString();
            }

            Assert.That(Literal(null), Is.EqualTo("NULL"));
            Assert.That(Literal("a'b\\c\nd\r\0\u001a ñ"), Is.EqualTo("'a\\'b\\\\c\\nd\\r\\0\\Z ñ'"));
            Assert.That(Literal(new byte[] { 0, 0x27, 0xAB }), Is.EqualTo("X'0027AB'"));
            Assert.That(Literal(new byte[0]), Is.EqualTo("''"));
            Assert.That(Literal(true), Is.EqualTo("1"));
            Assert.That(Literal(1234.5m), Is.EqualTo("1234.5"));
            Assert.That(Literal(new DateTime(2026, 3, 10), "date"), Is.EqualTo("'2026-03-10'"));
            Assert.That(Literal(new DateTime(2026, 3, 10, 17, 30, 5, 123), "datetime"), Is.EqualTo("'2026-03-10 17:30:05.123000'"));
            Assert.That(Literal(-7L), Is.EqualTo("-7"));
        }

        [Test]
        public void The_stored_procedure_comes_from_the_schema_scripts()
        {
            var procedures = DatabaseExporter.StoredProcedures(global::ProbetaControl.Data.Schema.SchemaInfo.RequiredVersion);

            Assert.That(procedures, Has.Count.EqualTo(1));
            Assert.That(procedures[0], Does.StartWith("CREATE PROCEDURE DeleteSpecimenPhoto(").And.EndWith("END"));
            Assert.That(DatabaseExporter.StoredProcedures(13), Is.Empty);
        }
    }
}
