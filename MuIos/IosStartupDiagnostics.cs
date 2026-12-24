using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace MuIos
{
    /// <summary>
    /// Very early iOS startup diagnostics. Runs before MonoGame is created so that:
    ///  - the app's Documents folder is never empty (iOS hides empty apps from the Files app),
    ///  - a writable place for game data (Documents/Data) always exists,
    ///  - startup crashes are captured in Documents/startup.log.
    /// </summary>
    internal static class IosStartupDiagnostics
    {
        public const string DataFolderName = "Data";
        public const string LogFileName = "startup.log";

        private static readonly object SyncRoot = new object();
        private static string _documentsPath;
        private static string _logPath;

        public static string DocumentsPath => _documentsPath;
        public static string LogPath => _logPath;

        /// <summary>
        /// Must be called as the first statement of the app entry point.
        /// </summary>
        public static void Initialize()
        {
            try
            {
                _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (string.IsNullOrEmpty(_documentsPath))
                    _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
                if (string.IsNullOrEmpty(_documentsPath))
                    _documentsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");

                Directory.CreateDirectory(_documentsPath);
                _logPath = Path.Combine(_documentsPath, LogFileName);

                // Register handlers before anything else can throw.
                AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
                TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

                WriteLogLines(
                    "===== MuIos startup =====",
                    $"Time (local): {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}",
                    $"Time (UTC):   {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff}",
                    $"Documents:    {_documentsPath}",
                    $"BaseDir:      {AppContext.BaseDirectory}",
                    $"CurrentDir:   {SafeCurrentDirectory()}",
                    $"MainBundle:   {SafeMainBundlePath()}",
                    $"OS:           {Environment.OSVersion}",
                    $"Runtime:      {Environment.Version}");

                // Make sure the data folder the game will read from exists.
                var dataPath = ResolveGameDataPath();
                Directory.CreateDirectory(dataPath);
                WriteLogLines(
                    $"Data path:    {dataPath}",
                    $"Data exists:  {Directory.Exists(dataPath)}",
                    $"Data entries: {CountDataEntries(dataPath)}");

                LogSettingsStatus();
            }
            catch (Exception ex)
            {
                LogException("IosStartupDiagnostics.Initialize", ex);
            }
        }

        private static string ResolveGameDataPath()
        {
            var docs = _documentsPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var documentsDataPath = Path.Combine(docs, DataFolderName);

            try
            {
                var dataPath = Client.Main.Constants.DataPath;
                if (!string.IsNullOrEmpty(dataPath) && !IsInsideAppBundle(dataPath))
                    return dataPath;

                if (!string.IsNullOrEmpty(dataPath))
                    WriteLogLines($"WARNING: Constants.DataPath points inside read-only app bundle ({dataPath}); redirecting to {documentsDataPath}");

                Client.Main.Constants.DataPath = documentsDataPath;
            }
            catch (Exception ex)
            {
                LogException("Constants.DataPath", ex);
            }

            return documentsDataPath;
        }

        private static bool IsInsideAppBundle(string path)
        {
            try
            {
                var fullPath = Path.GetFullPath(path);
                var baseDir = AppContext.BaseDirectory;
                if (!string.IsNullOrEmpty(baseDir))
                {
                    var fullBase = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar);
                    if (string.Equals(fullPath, fullBase, StringComparison.Ordinal) ||
                        fullPath.StartsWith(fullBase + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        return true;
                }

                var bundlePath = SafeMainBundlePath();
                if (!string.IsNullOrEmpty(bundlePath) && !bundlePath.StartsWith("error:", StringComparison.Ordinal))
                {
                    var fullBundle = Path.GetFullPath(bundlePath).TrimEnd(Path.DirectorySeparatorChar);
                    if (string.Equals(fullPath, fullBundle, StringComparison.Ordinal) ||
                        fullPath.StartsWith(fullBundle + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        return true;
                }
            }
            catch (Exception)
            {
                // ignore
            }

            return false;
        }

        private static string CountDataEntries(string dataPath)
        {
            try
            {
                if (!Directory.Exists(dataPath))
                    return "missing";

                int files = 0;
                int dirs = 0;

                foreach (var _ in Directory.EnumerateFiles(dataPath, "*", SearchOption.TopDirectoryOnly))
                    files += 1;

                foreach (var _ in Directory.EnumerateDirectories(dataPath, "*", SearchOption.TopDirectoryOnly))
                    dirs += 1;

                bool hasLocal = Directory.Exists(Path.Combine(dataPath, "Local"));
                return $"files={files}, dirs={dirs}, Local={hasLocal}";
            }
            catch (Exception ex)
            {
                LogException("CountDataEntries", ex);
                return "error";
            }
        }

        private static void LogSettingsStatus()
        {
            var baseDir = AppContext.BaseDirectory ?? string.Empty;
            var candidates = new[]
            {
                Path.Combine(baseDir, Client.Main.Constants.SETTINGS_PATH),
                Path.Combine(_documentsPath ?? string.Empty, Client.Main.Constants.SETTINGS_PATH),
                SafeFullPath(Client.Main.Constants.SETTINGS_PATH)
            };

            var sb = new StringBuilder();
            sb.AppendLine("appsettings.json candidates:");
            foreach (var candidate in candidates)
            {
                if (string.IsNullOrEmpty(candidate))
                    continue;
                sb.AppendLine($"  - {candidate} -> {(File.Exists(candidate) ? "found" : "MISSING")}");
            }

            WriteLogLines(sb.ToString().TrimEnd());
        }

        private static string SafeCurrentDirectory()
        {
            try { return Environment.CurrentDirectory; }
            catch (Exception ex) { return $"error: {ex.GetType().Name}"; }
        }

        private static string SafeMainBundlePath()
        {
            try { return Foundation.NSBundle.MainBundle.BundlePath; }
            catch (Exception ex) { return $"error: {ex.GetType().Name}"; }
        }

        private static string SafeFullPath(string relativePath)
        {
            try { return Path.GetFullPath(relativePath); }
            catch (Exception) { return string.Empty; }
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            LogException("AppDomain.UnhandledException", e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "unknown"));
        }

        private static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            LogException("TaskScheduler.UnobservedTaskException", e.Exception);
            e.SetObserved();
        }

        public static void Log(string message)
        {
            WriteLogLines($"[{DateTime.Now:HH:mm:ss.fff}] {message}");
        }

        public static void LogException(string context, Exception ex)
        {
            if (ex == null)
            {
                WriteLogLines($"[{DateTime.Now:HH:mm:ss.fff}] EXCEPTION in {context}: (null)");
                return;
            }

            WriteLogLines(
                $"[{DateTime.Now:HH:mm:ss.fff}] EXCEPTION in {context}: {ex.GetType().FullName}: {ex.Message}",
                ex.ToString());
        }

        /// <summary>
        /// Appends lines to Documents/startup.log. Never throws.
        /// </summary>
        private static void WriteLogLines(params string[] lines)
        {
            if (lines == null || lines.Length == 0)
                return;

            lock (SyncRoot)
            {
                try
                {
                    var path = _logPath;
                    if (string.IsNullOrEmpty(path))
                    {
                        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                        if (string.IsNullOrEmpty(docs))
                            return;
                        Directory.CreateDirectory(docs);
                        path = Path.Combine(docs, LogFileName);
                        _logPath = path;
                    }

                    using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                    foreach (var line in lines)
                        writer.WriteLine(line);
                    writer.Flush();
                }
                catch (Exception)
                {
                    // Diagnostics must never crash the app.
                }
            }
        }
    }
}
