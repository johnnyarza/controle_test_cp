using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using MySqlConnector;
using ProbetaControl.Services;

namespace ProbetaControl.LegacyImport
{
    /// <summary>
    /// Import of the legacy cp_db into the new database (phase 7).
    ///   LegacyImport --check   reads everything, writes and checks it, then rolls back; prints the report
    ///   LegacyImport           the real import, into an empty database
    ///   --replace              trial phase: the database may hold data; it is deleted and cp_db imported again
    ///                          (users and shared settings stay). Asks to type the database name.
    ///   --final                switch day: marks the database as production; no import or replace after it.
    /// Source: --source-host/--source-port/--source-db/--source-user (default localhost:3306, cp_db, root), read-only.
    /// Target: --target-host/--target-port/--target-db/--target-user (default localhost:3306, probeta_control,
    /// specimen_admin). Passwords are asked for (or taken from LEGACY_SOURCE_PASSWORD / LEGACY_TARGET_PASSWORD), never saved.
    /// --report file (default import-report.txt).
    /// Opened with a double click (no console of its own) or with --ventana, it shows the import window instead.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--ventana" || args.Length == 0 && OwnsConsole())
            {
                return ShowWindow();
            }

            Console.OutputEncoding = Encoding.UTF8;
            try
            {
                var options = Options.Parse(args);
                options.Source.Password = Environment.GetEnvironmentVariable("LEGACY_SOURCE_PASSWORD")
                    ?? AskPassword($"Contraseña de {options.Source.UserName} en {options.Source.Host} ({options.Source.Database}): ");
                options.Target.Password = Environment.GetEnvironmentVariable("LEGACY_TARGET_PASSWORD")
                    ?? AskPassword($"Contraseña de {options.Target.UserName} en {options.Target.Host} ({options.Target.Database}): ");
                if (!options.Check && (options.Replace || options.Final) && !Confirm(options))
                {
                    Console.Error.WriteLine("Cancelado: no se cambió nada.");
                    return 3;
                }

                var mode = new ImportMode { Commit = !options.Check, Replace = options.Replace, Final = options.Final };
                var report = ImportRunner.RunAsync(options.Source, options.Target, mode, Console.WriteLine).GetAwaiter().GetResult();
                File.WriteAllText(options.ReportPath, report, Encoding.UTF8);
                Console.WriteLine();
                Console.WriteLine(report);
                Console.WriteLine("Informe guardado en " + Path.GetFullPath(options.ReportPath));
                return 0;
            }
            catch (UsageException ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 2;
            }
            catch (ImportException ex)
            {
                Console.Error.WriteLine("ERROR: " + ex.Message);
                return 1;
            }
            catch (MySqlException ex)
            {
                Console.Error.WriteLine("ERROR de MySQL: " + ex.Message);
                return 1;
            }
        }

        /// <summary>--replace and --final change the database for good: the person types its name to go on.</summary>
        private static bool Confirm(Options options)
        {
            var name = options.Target.Database;
            Console.WriteLine();
            Console.WriteLine("ATENCIÓN: " + ImportWindowViewModel.Warning(options.Source, options.Target,
                new ImportMode { Replace = true, Final = options.Final }));
            Console.Write($"Para continuar escriba el nombre de la base de datos ({name}): ");
            return string.Equals(Console.ReadLine()?.Trim(), name, StringComparison.Ordinal);
        }

        [DllImport("kernel32.dll")]
        private static extern uint GetConsoleProcessList(uint[] processIds, uint count);

        [DllImport("kernel32.dll")]
        private static extern bool FreeConsole();

        /// <summary>True when Windows made a console just for this process (double click), not when run from cmd.</summary>
        private static bool OwnsConsole() => GetConsoleProcessList(new uint[2], 2) == 1;

        /// <summary>The import window, with the program's own look. Reports are saved next to the tool.</summary>
        private static int ShowWindow()
        {
            FreeConsole();
            AppCulture.Apply();
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            foreach (var dictionary in new[] { "Themes/Controls.xaml", "Views/Converters.xaml" })
            {
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/ProbetaControl;component/" + dictionary, UriKind.Absolute),
                });
            }

            ImportWindow window = null;
            var viewModel = new ImportWindowViewModel((warning, name) => window.ConfirmByName(warning, name),
                AppDomain.CurrentDomain.BaseDirectory);
            window = new ImportWindow(viewModel);
            return app.Run(window);
        }

        private static string AskPassword(string prompt)
        {
            Console.Write(prompt);
            var text = new StringBuilder();
            for (var key = Console.ReadKey(true); key.Key != ConsoleKey.Enter; key = Console.ReadKey(true))
            {
                if (key.Key == ConsoleKey.Backspace && text.Length > 0)
                {
                    text.Length--;
                }
                else if (!char.IsControl(key.KeyChar))
                {
                    text.Append(key.KeyChar);
                }
            }

            Console.WriteLine();
            return text.ToString();
        }
    }

    /// <summary>Read → plan → write (or check) → report text. Used by Program and the tests.</summary>
    public static class ImportRunner
    {
        public static async Task<string> RunAsync(ConnectionSettings source, ConnectionSettings target, ImportMode mode, Action<string> progress)
        {
            progress($"Leyendo {source.Database} en {source.Host}:{source.Port} (solo lectura)…");
            var data = await LegacyReader.ReadAsync(source.BuildConnectionString());
            var plan = ImportPlanner.Plan(data);
            var what = mode.Replace ? "el reemplazo de los datos de" : "la importación en";
            progress(!mode.Commit
                ? $"Comprobando {what} {target.Database} (no se guarda nada)…"
                : mode.Replace ? $"Reemplazando los datos de {target.Database}…" : $"Importando en {target.Database}…");
            var result = await ImportWriter.WriteAsync(target.BuildConnectionString(), plan, mode);

            var text = new StringBuilder();
            text.AppendLine(!mode.Commit ? "COMPROBACIÓN (no se guardó nada)"
                : mode.Final ? "IMPORTACIÓN FINAL REALIZADA"
                : "IMPORTACIÓN REALIZADA");
            text.AppendLine(string.Format(CultureInfo.InvariantCulture, "Fecha: {0:dd/MM/yyyy HH:mm}", DateTime.Now));
            text.AppendLine($"Origen: {source.Database} en {source.Host}:{source.Port}   Destino: {target.Database} en {target.Host}:{target.Port}");
            if (mode.Replace)
            {
                text.AppendLine();
                text.AppendLine((mode.Commit ? "Se borraron" : "Se borrarían") + " los datos anteriores de la base de datos nueva (fase de prueba):");
                foreach (var (table, rows) in result.Removed)
                {
                    text.AppendLine($"  {table}: {rows}");
                }

                text.AppendLine($"Se conservan los usuarios ({result.UsersKept}), los datos del informe, el logo, el sello y la configuración de etiquetas.");
            }

            if (mode.Final)
            {
                text.AppendLine(mode.Commit
                    ? "Base de datos marcada como de producción: ya no se puede reemplazar ni volver a importar."
                    : "Con --final, la base de datos quedaría marcada como de producción.");
            }

            text.AppendLine();
            text.Append(plan.Report.ToText());
            text.AppendLine("Próximos números (después de todos los del sistema anterior, también los borrados):");
            foreach (var pair in plan.NextIds)
            {
                text.AppendLine($"  {pair.Key}: {pair.Value}");
            }

            return text.ToString();
        }
    }

    internal sealed class UsageException : Exception
    {
        public UsageException(string message)
            : base(message)
        {
        }
    }

    internal sealed class Options
    {
        public ConnectionSettings Source { get; } = new ConnectionSettings { Host = "localhost", Database = "cp_db", UserName = "root" };

        public ConnectionSettings Target { get; } = new ConnectionSettings { Host = "localhost", UserName = "specimen_admin" };

        public bool Check { get; private set; }

        public bool Replace { get; private set; }

        public bool Final { get; private set; }

        public string ReportPath { get; private set; } = "import-report.txt";

        public static Options Parse(string[] args)
        {
            var options = new Options();
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new UsageException("Falta el valor de " + args[i]);
                switch (args[i])
                {
                    case "--check": options.Check = true; break;
                    case "--replace": options.Replace = true; break;
                    case "--final": options.Final = true; break;
                    case "--report": options.ReportPath = Next(); break;
                    case "--source-host": options.Source.Host = Next(); break;
                    case "--source-port": options.Source.Port = uint.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--source-db": options.Source.Database = Next(); break;
                    case "--source-user": options.Source.UserName = Next(); break;
                    case "--target-host": options.Target.Host = Next(); break;
                    case "--target-port": options.Target.Port = uint.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--target-db": options.Target.Database = Next(); break;
                    case "--target-user": options.Target.UserName = Next(); break;
                    default:
                        throw new UsageException("Uso: LegacyImport [--check] [--replace] [--final] [--report archivo] [--source-host h] [--source-port p] " +
                            "[--source-db cp_db] [--source-user root] [--target-host h] [--target-port p] [--target-db probeta_control] " +
                            "[--target-user specimen_admin]");
                }
            }

            return options;
        }
    }
}
