using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using MySqlConnector;
using ProbetaControl.Data;
using ProbetaControl.Data.Schema;
using ProbetaControl.Models;
using ProbetaControl.Services;

namespace ProbetaControl.LegacyImport
{
    public sealed class ImportException : Exception
    {
        public ImportException(string message, Exception inner = null)
            : base(message, inner)
        {
        }
    }

    /// <summary>How the import treats the new database.</summary>
    public sealed class ImportMode
    {
        /// <summary>False = check only: everything is written and checked, then rolled back.</summary>
        public bool Commit { get; set; }

        /// <summary>
        /// Trial phase: the new database may already hold data (a previous import plus what testers typed). It is
        /// removed in the same transaction and imported again; users and shared settings (report texts, logo, stamp,
        /// labels) stay.
        /// </summary>
        public bool Replace { get; set; }

        /// <summary>Switch day: marks the database as production, so it is never replaced or imported into again.</summary>
        public bool Final { get; set; }
    }

    /// <summary>What a replace removed: rows per table, in the order they were deleted.</summary>
    public sealed class ImportWriteResult
    {
        public List<(string Table, long Rows)> Removed { get; } = new List<(string Table, long Rows)>();

        public long UsersKept { get; set; }
    }

    /// <summary>
    /// Writes an <see cref="ImportPlan"/> into the new database with the original numbers, in one transaction, with an
    /// audit row per record (machine "IMPORTACION cp_db", user admin). The database must be empty, unless
    /// <see cref="ImportMode.Replace"/> (trial phase): then its data, photos and their audit rows are deleted in the
    /// same transaction first. Needs an account with structure rights (specimen_admin): after the commit, the next
    /// numbers are set with ALTER TABLE, so a new record never gets a legacy number, deleted ones included.
    /// </summary>
    public static class ImportWriter
    {
        public const string MachineName = "IMPORTACION cp_db";

        /// <summary>AppSettings key written by a final import ("2026-12-05 14:30"); while it exists nothing is imported.</summary>
        public const string FinalKey = "LegacyImportFinal";

        private static readonly string[] DataTables = { "Clients", "Providers", "Materials", "ConcreteDesigns", "CompressionTests", "Specimens" };

        /// <summary>What a replace deletes, children first (foreign keys).</summary>
        private static readonly string[] ReplacedTables =
        {
            "SpecimenPhotos", "Specimens", "CompressionTests", "ConcreteDesignMaterials", "ConcreteDesigns", "Materials", "Providers", "Clients",
        };

        /// <summary>Audit rows of the replaced data: their record numbers would point at imported records.</summary>
        private static readonly string[] AuditedTables =
        {
            "SpecimenPhotos", "Specimens", "CompressionTests", "ConcreteDesigns", "Materials", "Providers", "Clients",
        };

        public static async Task<ImportWriteResult> WriteAsync(string targetConnectionString, ImportPlan plan, ImportMode mode)
        {
            var result = new ImportWriteResult();
            using (var connection = new MySqlConnection(targetConnectionString))
            {
                await connection.OpenAsync();
                await CheckTargetAsync(connection, targetConnectionString, mode);

                var admin = await connection.QuerySingleOrDefaultAsync<User>("SELECT Id, UserName, Role FROM Users WHERE UserName = 'admin'")
                    ?? throw new ImportException("La base de datos nueva no tiene el usuario admin.");
                var audit = new AppSession(MachineName);
                audit.SignIn(admin);
                result.UsersKept = await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM Users");

                using (var transaction = await connection.BeginTransactionAsync())
                {
                    if (mode.Replace)
                    {
                        await RemoveTrialDataAsync(connection, transaction, result);
                    }

                    await InsertAllAsync(connection, transaction, plan, audit);
                    await VerifyAsync(connection, transaction, plan);
                    if (mode.Final)
                    {
                        await connection.ExecuteAsync("INSERT INTO AppSettings (SettingKey, TextValue) VALUES (@key, @value)",
                            new { key = FinalKey, value = DateTime.Now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) },
                            transaction);
                    }

                    if (mode.Commit)
                    {
                        await transaction.CommitAsync();
                    }
                    else
                    {
                        await transaction.RollbackAsync();
                    }
                }

                // ALTER commits on its own, so it runs after the data is in (on a replaced database the old rows are
                // gone by then, so the counters can come down to the legacy ones). A check run leaves them alone.
                if (mode.Commit)
                {
                    foreach (var pair in plan.NextIds)
                    {
                        await connection.ExecuteAsync($"ALTER TABLE {pair.Key} AUTO_INCREMENT = {pair.Value}");
                    }

                    await VerifyNextIdsAsync(connection, plan);
                }
            }

            return result;
        }

        private static async Task CheckTargetAsync(MySqlConnection connection, string connectionString, ImportMode mode)
        {
            var version = await new SchemaMigrator(connectionString).GetCurrentVersionAsync();
            if (version != SchemaInfo.RequiredVersion)
            {
                throw new ImportException($"La base de datos nueva está en la versión {version}; esta herramienta necesita la " +
                    $"{SchemaInfo.RequiredVersion}. Actualícela primero con el programa (\"Actualizar base de datos\").");
            }

            var final = await connection.ExecuteScalarAsync<string>("SELECT TextValue FROM AppSettings WHERE SettingKey = @key", new { key = FinalKey });
            if (final != null)
            {
                throw new ImportException($"Esta base de datos ya recibió la importación final ({final}): es la de producción y " +
                    "no se reemplaza ni se vuelve a importar.");
            }

            if (mode.Replace)
            {
                return;
            }

            foreach (var table in DataTables)
            {
                if (await connection.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM {table}") > 0)
                {
                    throw new ImportException($"La base de datos nueva ya tiene datos ({table}). La importación se hace en una base " +
                        "de datos vacía; para reemplazar los datos de la fase de prueba use \"Reemplazar\" (--replace).");
                }
            }
        }

        /// <summary>Deletes the trial data (and its audit rows) inside the import's transaction; users and settings stay.</summary>
        private static async Task RemoveTrialDataAsync(MySqlConnection c, MySqlTransaction t, ImportWriteResult result)
        {
            foreach (var table in ReplacedTables)
            {
                result.Removed.Add((table, await c.ExecuteAsync($"DELETE FROM {table}", transaction: t)));
            }

            result.Removed.Add(("AuditLog", await c.ExecuteAsync("DELETE FROM AuditLog WHERE TableName IN @tables",
                new { tables = AuditedTables }, t)));
        }

        private static async Task InsertAllAsync(MySqlConnection c, MySqlTransaction t, ImportPlan plan, AppSession audit)
        {
            await InsertAsync(c, t, audit, "Clients", plan.Clients, r => r.Id,
                "INSERT INTO Clients (Id, Name, Phone, Address, Email) VALUES (@Id, @Name, @Phone, @Address, @Email)");
            await InsertAsync(c, t, audit, "Providers", plan.Providers, r => r.Id,
                "INSERT INTO Providers (Id, Name, Phone, Address, Email) VALUES (@Id, @Name, @Phone, @Address, @Email)");
            await InsertAsync(c, t, audit, "Materials", plan.Materials, r => r.Id,
                "INSERT INTO Materials (Id, Name, MaterialType, ProviderId) VALUES (@Id, @Name, @MaterialType, @ProviderId)");
            await InsertAsync(c, t, audit, "ConcreteDesigns", plan.Designs, r => r.Id,
                "INSERT INTO ConcreteDesigns (Id, Description, Fck, Slump) VALUES (@Id, @Description, @Fck, @Slump)");
            var rows = plan.Designs.SelectMany(d => d.Materials.Select(m => new { DesignId = d.Id, m.Position, m.MaterialId, m.QuantityKgPerM3 }));
            await c.ExecuteAsync(
                "INSERT INTO ConcreteDesignMaterials (ConcreteDesignId, Position, MaterialId, QuantityKgPerM3) " +
                "VALUES (@DesignId, @Position, @MaterialId, @QuantityKgPerM3)", rows, t);
            await InsertAsync(c, t, audit, "CompressionTests", plan.Tests, r => r.Id,
                "INSERT INTO CompressionTests (Id, ClientId, ConcreteProviderId, ConcreteDesignId, ProjectName, Address, TestDate) " +
                "VALUES (@Id, @ClientId, @ConcreteProviderId, @ConcreteDesignId, @ProjectName, @Address, @TestDate)");
            await InsertAsync(c, t, audit, "Specimens", plan.Specimens, r => r.Id,
                "INSERT INTO Specimens (Id, CompressionTestId, PublicCode, Code, Slump, MoldDate, RuptureDate, DiameterCm, HeightCm, " +
                "WeightKg, RuptureLoadTon, IsLocked) VALUES (@Id, @CompressionTestId, @PublicCode, @Code, @Slump, @MoldDate, @RuptureDate, " +
                "@DiameterCm, @HeightCm, @WeightKg, @RuptureLoadTon, @IsLocked)");
        }

        private static async Task InsertAsync<T>(MySqlConnection c, MySqlTransaction t, AppSession audit, string table,
            IEnumerable<T> records, Func<T, int> id, string sql)
            where T : IAuditable
        {
            foreach (var record in records)
            {
                try
                {
                    await c.ExecuteAsync(sql, record, t);
                    await AuditWriter.InsertedAsync(c, t, audit, table, id(record), record, CancellationToken.None);
                }
                catch (MySqlException ex)
                {
                    throw new ImportException($"No se pudo importar {table} Nº {id(record)}: {ex.Message}", ex);
                }
            }
        }

        /// <summary>Every planned number is in the new database (still inside the transaction).</summary>
        private static async Task VerifyAsync(MySqlConnection c, MySqlTransaction t, ImportPlan plan)
        {
            async Task Check(string table, IEnumerable<int> expected)
            {
                var ids = new HashSet<int>(await c.QueryAsync<int>($"SELECT Id FROM {table}", transaction: t));
                var missing = expected.Where(i => !ids.Contains(i)).ToList();
                if (missing.Count > 0 || ids.Count != expected.Count())
                {
                    throw new ImportException($"Comprobación fallida en {table}: faltan los Nº {string.Join(", ", missing.Take(20))}. No se guardó nada.");
                }
            }

            await Check("Clients", plan.Clients.Select(r => r.Id));
            await Check("Providers", plan.Providers.Select(r => r.Id));
            await Check("Materials", plan.Materials.Select(r => r.Id));
            await Check("ConcreteDesigns", plan.Designs.Select(r => r.Id));
            await Check("CompressionTests", plan.Tests.Select(r => r.Id));
            await Check("Specimens", plan.Specimens.Select(r => r.Id));
        }

        /// <summary>After the commit: each table will give its next record a number after every legacy one.</summary>
        private static async Task VerifyNextIdsAsync(MySqlConnection c, ImportPlan plan)
        {
            await c.ExecuteAsync("SET SESSION information_schema_stats_expiry = 0");
            foreach (var pair in plan.NextIds)
            {
                var next = await c.ExecuteScalarAsync<long?>(
                    "SELECT AUTO_INCREMENT FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table",
                    new { table = pair.Key });
                if (next == null || next < pair.Value)
                {
                    throw new ImportException($"Los datos se importaron, pero {pair.Key} daría el Nº {next} a un registro nuevo " +
                        $"(debe ser {pair.Value} o más). Ejecute: ALTER TABLE {pair.Key} AUTO_INCREMENT = {pair.Value};");
                }
            }
        }
    }
}
