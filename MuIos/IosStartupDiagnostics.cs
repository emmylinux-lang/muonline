using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace MuIos
{
    /// <summary>
    /// Early iOS startup diagnostics. Runs before MonoGame is created so that:
    ///  - the app's Documents folder is never empty (iOS hides empty apps from the Files app),
    ///  - a writable place for game data (Documents/Data) always exists,
    ///  - default appsettings.json is copied from the app bundle if missing,
    ///  - Console/Trace/ILogger output and lifecycle/crash diagnostics are captured in Documents/startup.log.
    /// </summary>
    internal static class IosStartupDiagnostics
    {
        public const string DataFolderName = "Data";
        public const string LogFileName = "startup.log";
        private const long MaxLogBytes = 512 * 1024; // ~512 KB cap
        private const long TrimTargetBytes = 256 * 1024;

        private static readonly object SyncRoot = new object();
        private static string _documentsPath;
        private static string _logPath;
        private static bool _initialized;
        private static bool _streamsRedirected;
        private static bool _objCHooksInstalled;

        public static bool EnableStreamRedirection { get; set; } = false;
        public static string DocumentsPath => _documentsPath;
        public static string LogPath => _logPath;

        /// <summary>
        /// Must be called as the first statement of the app entry point.
        /// </summary>
        public static void Initialize()
        {
            if (_initialized)
                return;
            _initialized = true;

            try
            {
                _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (string.IsNullOrEmpty(_documentsPath))
                    _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
                if (string.IsNullOrEmpty(_documentsPath))
                    _documentsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");

                Directory.CreateDirectory(_documentsPath);
                _logPath = Path.Combine(_documentsPath, LogFileName);

                AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
                TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
                InstallObjCExceptionHooks();

                WriteLogLines(
                    "===== MuIos startup =====",
                    $"Time (local): {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}",
                    $"Time (UTC):   {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff}",
                    $"Documents:    {_documentsPath}",
                    $"BaseDir:      {AppContext.BaseDirectory}",
                    $"CurrentDir:   {SafeCurrentDirectory()}",
                    $"MainBundle:   {SafeMainBundlePath()}",
                    $"OS:           {Environment.OSVersion}",
                    $"Runtime:      {Environment.Version}",
                    $"Arch:         {RuntimeInformation.ProcessArchitecture}, Is64Bit={Environment.Is64BitProcess}");

                LogInfoPlistDiagnostics();
                if (EnableStreamRedirection)
                    RedirectSystemStreams();
                else
                    Log("Console/Trace redirection to startup.log disabled by default (lifecycle + crash logging only).");

                var dataPath = ResolveGameDataPath();
                Directory.CreateDirectory(dataPath);
                WriteLogLines(
                    $"Data path:    {dataPath}",
                    $"Data exists:  {Directory.Exists(dataPath)}",
                    $"Data entries: {CountDataEntries(dataPath)}",
                    $"Local sample: {SampleLocalEntries(dataPath, 10)}");

                EnsureDefaultSettingsCopied();
                LogSettingsStatus();
            }
            catch (Exception ex)
            {
                LogException("IosStartupDiagnostics.Initialize", ex);
            }
        }

        public static bool HasSceneManifest()
        {
            try
            {
                return Foundation.NSBundle.MainBundle.ObjectForInfoDictionary("UIApplicationSceneManifest") != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void InstallObjCExceptionHooks()
        {
            if (_objCHooksInstalled)
                return;
            _objCHooksInstalled = true;

            try
            {
                ObjCRuntime.Runtime.MarshalManagedException += OnMarshalManagedException;
                ObjCRuntime.Runtime.MarshalObjectiveCException += OnMarshalObjectiveCException;
                Log("Hooked ObjCRuntime.Runtime.MarshalManagedException and MarshalObjectiveCException.");
            }
            catch (Exception ex)
            {
                LogException("InstallObjCExceptionHooks", ex);
            }
        }

        private static void OnMarshalManagedException(object sender, ObjCRuntime.MarshalManagedExceptionEventArgs args)
        {
            try
            {
                var ex = args?.Exception;
                var mode = args != null ? args.ExceptionMode.ToString() : "unknown";
                WriteLogLines(
                    $"[{DateTime.Now:HH:mm:ss.fff}] MARSHAL_MANAGED_EXCEPTION (mode={mode}): {ex?.GetType().FullName ?? "null"}: {ex?.Message ?? "(null)"}",
                    ex?.ToString() ?? "(no managed stack trace)");
            }
            catch (Exception)
            {
                // Never throw from exception-marshaling diagnostics.
            }
        }

        private static void OnMarshalObjectiveCException(object sender, ObjCRuntime.MarshalObjectiveCExceptionEventArgs args)
        {
            try
            {
                var nsEx = args?.Exception;
                var mode = args != null ? args.ExceptionMode.ToString() : "unknown";
                var symbols = nsEx?.CallStackSymbols;
                var stack = symbols != null && symbols.Length > 0
                    ? string.Join(Environment.NewLine, symbols)
                    : "(no call stack symbols)";
                WriteLogLines(
                    $"[{DateTime.Now:HH:mm:ss.fff}] MARSHAL_OBJC_EXCEPTION (mode={mode}): name={nsEx?.Name ?? "(null)"}, reason={nsEx?.Reason ?? "(null)"}",
                    $"Description: {nsEx?.Description ?? "(null)"}",
                    $"UserInfo: {nsEx?.UserInfo?.Description ?? "(null)"}",
                    stack);
            }
            catch (Exception)
            {
                // Never throw from exception-marshaling diagnostics.
            }
        }

        private static void LogInfoPlistDiagnostics()
        {
            try
            {
                var bundle = Foundation.NSBundle.MainBundle;
                var hasScene = bundle.ObjectForInfoDictionary("UIApplicationSceneManifest") != null;
                var launchStoryboard = bundle.ObjectForInfoDictionary("UILaunchStoryboardName")?.ToString() ?? "(missing)";
                var minOs = bundle.ObjectForInfoDictionary("MinimumOSVersion")?.ToString() ?? "(missing)";
                var requiresFullScreen = bundle.ObjectForInfoDictionary("UIRequiresFullScreen")?.ToString() ?? "(missing)";
                var orientations = bundle.ObjectForInfoDictionary("UISupportedInterfaceOrientations")?.Description?.Replace("\n", " ") ?? "(missing)";
                WriteLogLines(
                    $"Info.plist:   SceneManifest={hasScene}, LaunchStoryboard='{launchStoryboard}', MinimumOS='{minOs}', RequiresFullScreen={requiresFullScreen}",
                    $"Orientations: {orientations}");
            }
            catch (Exception ex)
            {
                LogException("LogInfoPlistDiagnostics", ex);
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

        private static string SampleLocalEntries(string dataPath, int maxCount)
        {
            try
            {
                var localDir = Path.Combine(dataPath, "Local");
                if (!Directory.Exists(localDir))
                {
                    var match = Directory.EnumerateDirectories(dataPath, "*", SearchOption.TopDirectoryOnly)
                        .FirstOrDefault(d => string.Equals(Path.GetFileName(d), "Local", StringComparison.OrdinalIgnoreCase));
                    if (match == null)
                        return "missing";
                    localDir = match;
                }

                var entries = Directory.EnumerateFileSystemEntries(localDir, "*", SearchOption.TopDirectoryOnly)
                    .Take(maxCount)
                    .Select(Path.GetFileName)
                    .ToArray();

                return entries.Length == 0 ? "(empty)" : string.Join(", ", entries);
            }
            catch (Exception ex)
            {
                LogException("SampleLocalEntries", ex);
                return "error";
            }
        }

        private static void RedirectSystemStreams()
        {
            if (_streamsRedirected)
                return;
            _streamsRedirected = true;

            try
            {
                var origOut = Console.Out;
                var origErr = Console.Error;
                Console.SetOut(new TeeLogTextWriter(origOut, "STDOUT"));
                Console.SetError(new TeeLogTextWriter(origErr, "STDERR"));
                Trace.Listeners.Add(new DiagnosticsTraceListener());
                Trace.AutoFlush = true;
                Log("Redirected Console.Out, Console.Error, and Trace to startup.log.");
            }
            catch (Exception ex)
            {
                LogException("RedirectSystemStreams", ex);
            }
        }

        private static void EnsureDefaultSettingsCopied()
        {
            try
            {
                var settingsFile = Client.Main.Constants.SETTINGS_PATH;
                if (string.IsNullOrWhiteSpace(settingsFile) || Path.IsPathRooted(settingsFile))
                    return;

                var dstPath = Path.Combine(_documentsPath ?? string.Empty, settingsFile);
                if (File.Exists(dstPath))
                {
                    Log($"appsettings.json already exists in Documents: {dstPath}");
                    return;
                }

                var bundleSources = new[]
                {
                    Path.Combine(SafeMainBundlePath(), settingsFile),
                    Path.Combine(AppContext.BaseDirectory ?? string.Empty, settingsFile)
                };

                foreach (var src in bundleSources)
                {
                    if (!string.IsNullOrEmpty(src) && File.Exists(src))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dstPath)!);
                        File.Copy(src, dstPath, overwrite: false);
                        Log($"Copied default appsettings.json from '{src}' to '{dstPath}'.");
                        return;
                    }
                }

                Log("No bundled appsettings.json found to copy to Documents.");
            }
            catch (Exception ex)
            {
                LogException("EnsureDefaultSettingsCopied", ex);
            }
        }

        private static void LogSettingsStatus()
        {
            var baseDir = AppContext.BaseDirectory ?? string.Empty;
            var bundleDir = SafeMainBundlePath();
            var candidates = new[]
            {
                Path.Combine(baseDir, Client.Main.Constants.SETTINGS_PATH),
                Path.Combine(bundleDir, Client.Main.Constants.SETTINGS_PATH),
                Path.Combine(_documentsPath ?? string.Empty, Client.Main.Constants.SETTINGS_PATH),
                SafeFullPath(Client.Main.Constants.SETTINGS_PATH)
            };

            var sb = new StringBuilder();
            sb.AppendLine("appsettings.json candidates:");
            foreach (var candidate in candidates.Distinct(StringComparer.Ordinal))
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

        private static void EnforceLogSizeCap(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length <= MaxLogBytes)
                    return;

                var allBytes = File.ReadAllBytes(path);
                int startIndex = Math.Max(0, allBytes.Length - (int)TrimTargetBytes);
                while (startIndex < allBytes.Length && allBytes[startIndex] != (byte)'\n')
                    startIndex++;
                if (startIndex < allBytes.Length)
                    startIndex++;

                using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                var banner = Encoding.UTF8.GetBytes($"[{DateTime.Now:HH:mm:ss.fff}] [log truncated to keep <= 512KB]\n");
                fs.Write(banner, 0, banner.Length);
                if (startIndex < allBytes.Length)
                    fs.Write(allBytes, startIndex, allBytes.Length - startIndex);
                fs.Flush();
            }
            catch (Exception)
            {
                // Never fail logging due to truncation issues.
            }
        }

        /// <summary>
        /// Appends lines to Documents/startup.log with immediate flush and ~512 KB cap. Never throws.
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

                    EnforceLogSizeCap(path);

                    using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
                    {
                        AutoFlush = true
                    };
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

        private sealed class TeeLogTextWriter : TextWriter
        {
            private readonly TextWriter _inner;
            private readonly string _tag;
            private readonly StringBuilder _lineBuffer = new StringBuilder();

            public TeeLogTextWriter(TextWriter inner, string tag)
            {
                _inner = inner;
                _tag = tag;
            }

            public override Encoding Encoding => Encoding.UTF8;

            public override void Write(char value)
            {
                try { _inner?.Write(value); } catch { }
                lock (_lineBuffer)
                {
                    if (value == '\r')
                        return;
                    if (value == '\n')
                        FlushBufferNoLock();
                    else
                        _lineBuffer.Append(value);
                }
            }

            public override void WriteLine(string value)
            {
                try { _inner?.WriteLine(value); } catch { }
                Log($"[{_tag}] {value}");
            }

            public override void Flush()
            {
                try { _inner?.Flush(); } catch { }
                lock (_lineBuffer)
                {
                    if (_lineBuffer.Length > 0)
                        FlushBufferNoLock();
                }
            }

            private void FlushBufferNoLock()
            {
                var line = _lineBuffer.ToString();
                _lineBuffer.Clear();
                if (!string.IsNullOrEmpty(line))
                    Log($"[{_tag}] {line}");
            }
        }

        private sealed class DiagnosticsTraceListener : TraceListener
        {
            public override void Write(string message)
            {
                if (!string.IsNullOrEmpty(message))
                    Log($"[TRACE] {message}");
            }

            public override void WriteLine(string message)
            {
                if (!string.IsNullOrEmpty(message))
                    Log($"[TRACE] {message}");
            }
        }
    }
}
