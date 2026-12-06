using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MySqlConnector;
using ProbetaControl.Data.Schema;

namespace ProbetaControl.Data
{
    /// <summary>
    /// Writes the whole database as one SQL file that rebuilds it in an empty database: every table (structure as
    /// SHOW CREATE TABLE gives it, with its AUTO_INCREMENT), every row, and the stored procedures (from the program's
    /// own schema scripts: the app's account can't read their text from MySQL). All rows come from one consistent
    /// snapshot, read with the app's account; nothing is locked. Load it as root:
    /// <c>mysql -u root -p empty_database &lt; file.sql</c> (the file refuses a database that already has tables).
    /// </summary>
    public sealed class DatabaseExporter
    {
        /// <summary>Last line of a complete file.</summary>
        public const string EndMarker = "-- Fin de la copia de Probeta Control";

        /// <summary>A multi-row INSERT is closed after about this many characters (MySQL's packet limit is far larger).</summary>
        private const int StatementChars = 1000000;

        private const int ProgressEveryRows = 500;

        private static readonly char[] HexDigits = "0123456789ABCDEF".ToCharArray();

        private readonly DbConnectionFactory _db;

        public DatabaseExporter(DbConnectionFactory db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        /// <param name="headerLines">Comment lines for the top of the file (who, when, which PC).</param>
        /// <param name="progress">"Probetas: 12.000 filas"-style updates, by table.</param>
        public async Task<ExportSummary> ExportAsync(TextWriter writer, IEnumerable<string> headerLines, IProgress<string> progress,
            CancellationToken cancellationToken)
        {
            using (var connection = await _db.OpenAsync(cancellationToken).ConfigureAwait(false))
            {
                await ExecuteAsync(connection, "SET SESSION TRANSACTION ISOLATION LEVEL REPEATABLE READ", cancellationToken).ConfigureAwait(false);
                await ExecuteAsync(connection, "START TRANSACTION WITH CONSISTENT SNAPSHOT, READ ONLY", cancellationToken).ConfigureAwait(false);
                try
                {
                    return await WriteAsync(connection, writer, headerLines, progress, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    if (connection.State == System.Data.ConnectionState.Open)
                    {
                        await ExecuteAsync(connection, "ROLLBACK", CancellationToken.None).ConfigureAwait(false);
                    }
                }
            }
        }

        private async Task<ExportSummary> WriteAsync(MySqlConnection connection, TextWriter writer, IEnumerable<string> headerLines,
            IProgress<string> progress, CancellationToken cancellationToken)
        {
            var database = (string)await ScalarAsync(connection, "SELECT DATABASE()", cancellationToken).ConfigureAwait(false);
            var version = Convert.ToInt32(await ScalarAsync(connection, "SELECT COALESCE(MAX(Version), 0) FROM SchemaVersion", cancellationToken)
                .ConfigureAwait(false), CultureInfo.InvariantCulture);
            var tables = await ReadColumnsAsync(connection, cancellationToken).ConfigureAwait(false);

            foreach (var line in headerLines ?? Enumerable.Empty<string>())
            {
                await writer.WriteLineAsync("-- " + line).ConfigureAwait(false);
            }

            await writer.WriteLineAsync(string.Format(CultureInfo.InvariantCulture,
                "-- Base de datos {0}, versión {1}: {2} tablas.", database, version, tables.Count)).ConfigureAwait(false);
            await writer.WriteAsync(
                "--\n" +
                "-- Se carga en una base de datos VACÍA, como root, con el cliente de MySQL:\n" +
                "--   CREATE DATABASE nueva CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;\n" +
                "--   mysql -u root -p nueva < este_archivo.sql\n" +
                "-- Si la base de datos ya tiene tablas, se detiene enseguida (\"Subquery returns more than 1 row\") sin cambiar nada.\n\n" +
                "SET NAMES utf8mb4;\n" +
                "SET @OLD_SQL_MODE = @@SQL_MODE, SQL_MODE = 'NO_AUTO_VALUE_ON_ZERO';\n" +
                "SET @OLD_FOREIGN_KEY_CHECKS = @@FOREIGN_KEY_CHECKS, FOREIGN_KEY_CHECKS = 0;\n" +
                "SELECT IF((SELECT COUNT(*) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()) = 0, 'vacía'," +
                " (SELECT 1 UNION ALL SELECT 2)) AS BaseDeDatosVacia;\n").ConfigureAwait(false);

            var rowCounts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var table in tables)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(table.Name);
                var create = await ReadCreateTableAsync(connection, table.Name, cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync($"\n-- {table.Name}\n{create};\n").ConfigureAwait(false);
                rowCounts[table.Name] = await WriteRowsAsync(connection, writer, table, progress, cancellationToken).ConfigureAwait(false);
            }

            var procedures = StoredProcedures(version);
            foreach (var procedure in procedures)
            {
                await writer.WriteAsync($"\nDELIMITER ;;\n{procedure};;\nDELIMITER ;\n").ConfigureAwait(false);
            }

            await writer.WriteAsync(
                "\nSET FOREIGN_KEY_CHECKS = @OLD_FOREIGN_KEY_CHECKS;\n" +
                "SET SQL_MODE = @OLD_SQL_MODE;\n" +
                EndMarker + "\n").ConfigureAwait(false);
            await writer.FlushAsync().ConfigureAwait(false);

            return new ExportSummary(database, version, rowCounts, procedures.Count);
        }

        /// <summary>
        /// Base tables and their columns, by name; computed columns (AS (…) STORED / VIRTUAL) are left out, MySQL works them
        /// out again. Not EXTRA LIKE "%GENERATED%": that also matches DEFAULT CURRENT_TIMESTAMP ("DEFAULT_GENERATED"),
        /// and those dates must be copied.
        /// </summary>
        private static async Task<List<ExportTable>> ReadColumnsAsync(MySqlConnection connection, CancellationToken cancellationToken)
        {
            const string sql =
                "SELECT c.TABLE_NAME, c.COLUMN_NAME, c.DATA_TYPE FROM information_schema.COLUMNS c " +
                "JOIN information_schema.TABLES t ON t.TABLE_SCHEMA = c.TABLE_SCHEMA AND t.TABLE_NAME = c.TABLE_NAME " +
                "WHERE c.TABLE_SCHEMA = DATABASE() AND t.TABLE_TYPE = 'BASE TABLE' AND COALESCE(c.GENERATION_EXPRESSION, '') = '' " +
                "ORDER BY c.TABLE_NAME, c.ORDINAL_POSITION";
            var tables = new List<ExportTable>();
            using (var command = new MySqlCommand(sql, connection))
            using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var name = reader.GetString(0);
                    if (tables.Count == 0 || tables[tables.Count - 1].Name != name)
                    {
                        tables.Add(new ExportTable(name));
                    }

                    tables[tables.Count - 1].Columns.Add(new ExportColumn(reader.GetString(1), reader.GetString(2).ToLowerInvariant()));
                }
            }

            return tables;
        }

        private static async Task<string> ReadCreateTableAsync(MySqlConnection connection, string table, CancellationToken cancellationToken)
        {
            using (var command = new MySqlCommand("SHOW CREATE TABLE " + QuoteName(table), connection))
            using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                return reader.GetString(1);
            }
        }

        private static async Task<long> WriteRowsAsync(MySqlConnection connection, TextWriter writer, ExportTable table,
            IProgress<string> progress, CancellationToken cancellationToken)
        {
            var columnList = string.Join(", ", table.Columns.Select(c => QuoteName(c.Name)));
            var insert = $"INSERT INTO {QuoteName(table.Name)} ({columnList}) VALUES\n";
            long rows = 0;
            var statementChars = 0L;
            var line = new System.Text.StringBuilder();

            using (var command = new MySqlCommand($"SELECT {columnList} FROM {QuoteName(table.Name)}", connection))
            using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    line.Clear();
                    line.Append(statementChars == 0 ? insert : ",\n");
                    line.Append('(');
                    for (var i = 0; i < table.Columns.Count; i++)
                    {
                        if (i > 0)
                        {
                            line.Append(", ");
                        }

                        AppendValue(line, reader.IsDBNull(i) ? null : reader.GetValue(i), table.Columns[i].DataType);
                    }

                    line.Append(')');
                    await writer.WriteAsync(line.ToString()).ConfigureAwait(false);
                    statementChars += line.Length;
                    if (statementChars >= StatementChars)
                    {
                        await writer.WriteAsync(";\n").ConfigureAwait(false);
                        statementChars = 0;
                    }

                    rows++;
                    if (rows % ProgressEveryRows == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        progress?.Report(string.Format(CultureInfo.InvariantCulture, "{0}: {1} filas", table.Name, rows));
                    }
                }
            }

            if (statementChars > 0)
            {
                await writer.WriteAsync(";\n").ConfigureAwait(false);
            }

            return rows;
        }

        /// <summary>A SQL literal for <paramref name="value"/>; strings escaped for the default SQL mode (backslash escapes).</summary>
        internal static void AppendValue(System.Text.StringBuilder sql, object value, string dataType)
        {
            switch (value)
            {
                case null:
                    sql.Append("NULL");
                    return;
                case byte[] bytes:
                    if (bytes.Length == 0)
                    {
                        sql.Append("''");
                        return;
                    }

                    sql.Append("X'");
                    foreach (var b in bytes)
                    {
                        sql.Append(HexDigits[b >> 4]).Append(HexDigits[b & 0xF]);
                    }

                    sql.Append('\'');
                    return;
                case bool flag:
                    sql.Append(flag ? '1' : '0');
                    return;
                case DateTime date:
                    sql.Append('\'').Append(date.ToString(dataType == "date" ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss.ffffff",
                        CultureInfo.InvariantCulture)).Append('\'');
                    return;
                case TimeSpan time:
                    sql.Append('\'').Append(time.ToString("c", CultureInfo.InvariantCulture)).Append('\'');
                    return;
                case double number:
                    sql.Append(number.ToString("R", CultureInfo.InvariantCulture));
                    return;
                case float number:
                    sql.Append(number.ToString("R", CultureInfo.InvariantCulture));
                    return;
                case string text:
                    AppendString(sql, text);
                    return;
                case IFormattable formattable:
                    // Integers and decimals.
                    sql.Append(formattable.ToString(null, CultureInfo.InvariantCulture));
                    return;
                default:
                    AppendString(sql, Convert.ToString(value, CultureInfo.InvariantCulture));
                    return;
            }
        }

        private static void AppendString(System.Text.StringBuilder sql, string text)
        {
            sql.Append('\'');
            foreach (var c in text)
            {
                switch (c)
                {
                    case '\\': sql.Append("\\\\"); break;
                    case '\'': sql.Append("\\'"); break;
                    case '\0': sql.Append("\\0"); break;
                    case '\n': sql.Append("\\n"); break;
                    case '\r': sql.Append("\\r"); break;
                    case '\u001a': sql.Append("\\Z"); break;
                    default: sql.Append(c); break;
                }
            }

            sql.Append('\'');
        }

        /// <summary>
        /// The CREATE PROCEDURE statements of the schema scripts up to <paramref name="version"/>, the last one of each
        /// name (a later script may replace it; one that only drops it removes it). Without the final ";".
        /// </summary>
        internal static IReadOnlyList<string> StoredProcedures(int version)
        {
            var create = new Regex(@"^CREATE PROCEDURE\s+`?(\w+)`?.*?^END(?=;)", RegexOptions.Multiline | RegexOptions.Singleline);
            var drop = new Regex(@"^DROP PROCEDURE\s+(?:IF EXISTS\s+)?`?(\w+)`?", RegexOptions.Multiline);
            var procedures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (var script in SchemaScript.LoadEmbedded().Where(s => s.Version <= version))
            {
                var sql = script.Sql.Replace("\r\n", "\n");
                foreach (Match match in drop.Matches(sql))
                {
                    procedures.Remove(match.Groups[1].Value);
                }

                foreach (Match match in create.Matches(sql))
                {
                    var name = match.Groups[1].Value;
                    if (!order.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        order.Add(name);
                    }

                    procedures[name] = match.Value;
                }
            }

            return order.Where(procedures.ContainsKey).Select(name => procedures[name]).ToList();
        }

        private static string QuoteName(string name) => "`" + name.Replace("`", "``") + "`";

        private static async Task ExecuteAsync(MySqlConnection connection, string sql, CancellationToken cancellationToken)
        {
            using (var command = new MySqlCommand(sql, connection))
            {
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task<object> ScalarAsync(MySqlConnection connection, string sql, CancellationToken cancellationToken)
        {
            using (var command = new MySqlCommand(sql, connection))
            {
                return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        private sealed class ExportTable
        {
            public ExportTable(string name)
            {
                Name = name;
            }

            public string Name { get; }

            public List<ExportColumn> Columns { get; } = new List<ExportColumn>();
        }

        private sealed class ExportColumn
        {
            public ExportColumn(string name, string dataType)
            {
                Name = name;
                DataType = dataType;
            }

            public string Name { get; }

            /// <summary>information_schema DATA_TYPE, lower case ("date", "datetime", "mediumblob"…).</summary>
            public string DataType { get; }
        }
    }

    /// <summary>What an export wrote.</summary>
    public sealed class ExportSummary
    {
        public ExportSummary(string database, int schemaVersion, IReadOnlyDictionary<string, long> rowCounts, int procedureCount)
        {
            Database = database;
            SchemaVersion = schemaVersion;
            RowCounts = rowCounts;
            ProcedureCount = procedureCount;
        }

        public string Database { get; }

        public int SchemaVersion { get; }

        /// <summary>Rows per table name.</summary>
        public IReadOnlyDictionary<string, long> RowCounts { get; }

        public int ProcedureCount { get; }

        public long Rows(string table) => RowCounts.TryGetValue(table, out var rows) ? rows : 0;
    }
}
