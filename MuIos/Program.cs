using System;
using Foundation;
using UIKit;

namespace MuIos
{
    [Register("AppDelegate")]
    [Preserve(AllMembers = true)]
    public class Program : UIApplicationDelegate
    {
        private static readonly object StartLock = new object();
        private static bool _gameStarted;
        private static Client.Main.MuGame _game;

        internal static Client.Main.MuGame CurrentGame => _game;

        static Program()
        {
            IosStartupDiagnostics.Initialize();
            IosStartupDiagnostics.Log("AppDelegate static ctor entered.");
        }

        public Program()
        {
            IosStartupDiagnostics.Log("AppDelegate instance ctor entered.");
        }

        internal static void RunGame()
        {
            lock (StartLock)
            {
                if (_gameStarted)
                {
                    IosStartupDiagnostics.Log("RunGame() skipped (already started).");
                    return;
                }
                _gameStarted = true;
            }

            try
            {
                IosStartupDiagnostics.Log("MuGame creating...");
                _game = new Client.Main.MuGame();
                var gd = _game.GraphicsDevice;
                IosStartupDiagnostics.Log(
                    $"MuGame created. GraphicsDevice={(gd != null ? "ok" : "NULL")}, " +
                    $"Viewport={gd?.Viewport.Width}x{gd?.Viewport.Height}, " +
                    $"Profile={gd?.GraphicsProfile}, " +
                    $"CurrentScene={_game.ActiveScene?.GetType().Name ?? "null"}");
                IosStartupDiagnostics.Log("MuGame calling Run()...");
                _game.Run();
                gd = _game.GraphicsDevice;
                IosStartupDiagnostics.Log(
                    $"MuGame.Run() returned. GraphicsDevice={(gd != null ? "ok" : "NULL")}, " +
                    $"Viewport={gd?.Viewport.Width}x{gd?.Viewport.Height}, " +
                    $"Profile={gd?.GraphicsProfile}, " +
                    $"CurrentScene={_game.ActiveScene?.GetType().Name ?? "null"}");
            }
            catch (Exception ex)
            {
                IosStartupDiagnostics.LogException("Program.RunGame", ex);
                throw;
            }
        }

        private static void StartGameIfNoSceneManifest(string caller)
        {
            if (IosStartupDiagnostics.HasSceneManifest())
            {
                IosStartupDiagnostics.Log($"{caller}: UIApplicationSceneManifest present; deferring RunGame() to SceneDelegate.WillConnect.");
                return;
            }

            IosStartupDiagnostics.Log($"{caller}: no UIApplicationSceneManifest; calling RunGame() directly.");
            RunGame();
        }

        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        static void Main(string[] args)
        {
            // Must run before MonoGame / Client.Main is initialized: creates Documents/Data,
            // writes Documents/startup.log (so the app is visible in the Files app), copies
            // default appsettings.json, redirects Console/Trace, and hooks global/ObjC exception handlers.
            IosStartupDiagnostics.Initialize();

            Client.Main.MuGame.DiagnosticLog = IosStartupDiagnostics.Log;
            Client.Main.MuGame.DiagnosticException = IosStartupDiagnostics.LogException;

            IosStartupDiagnostics.Log($"Program.Main: calling UIApplication.Main (principal=null, delegate=typeof(Program) -> 'AppDelegate')...");
            try
            {
                UIApplication.Main(args, null, typeof(Program));
                IosStartupDiagnostics.Log("Program.Main: UIApplication.Main returned unexpectedly.");
            }
            catch (Exception ex)
            {
                IosStartupDiagnostics.LogException("Program.Main", ex);
                throw;
            }
        }

        public override bool WillFinishLaunching(UIApplication application, NSDictionary launchOptions)
        {
            IosStartupDiagnostics.Log($"AppDelegate.WillFinishLaunching entered (hasOptions={launchOptions != null}).");
            return true;
        }

        public override bool FinishedLaunching(UIApplication application, NSDictionary launchOptions)
        {
            IosStartupDiagnostics.Log($"AppDelegate.FinishedLaunching(UIApplication, NSDictionary) entered (hasOptions={launchOptions != null}).");
            StartGameIfNoSceneManifest("AppDelegate.FinishedLaunching(options)");
            return true;
        }

        public override void FinishedLaunching(UIApplication app)
        {
            IosStartupDiagnostics.Log("AppDelegate.FinishedLaunching(UIApplication) entered.");
            StartGameIfNoSceneManifest("AppDelegate.FinishedLaunching()");
        }

        public override UISceneConfiguration GetConfiguration(UIApplication application, UISceneSession connectingSceneSession, UISceneConnectionOptions options)
        {
            IosStartupDiagnostics.Log($"AppDelegate.GetConfiguration entered (role={connectingSceneSession?.Role}).");
            var config = connectingSceneSession != null
                ? new UISceneConfiguration("Default Configuration", connectingSceneSession.Role)
                : UISceneConfiguration.Create("Default Configuration", UIWindowSceneSessionRole.Application);
            config.SceneClass = new ObjCRuntime.Class(typeof(UIWindowScene));
            config.DelegateClass = new ObjCRuntime.Class(typeof(SceneDelegate));
            return config;
        }

        public override void OnActivated(UIApplication application)
        {
            IosStartupDiagnostics.Log($"AppDelegate.OnActivated (gameStarted={_gameStarted}).");
        }

        public override void OnResignActivation(UIApplication application)
        {
            IosStartupDiagnostics.Log("AppDelegate.OnResignActivation.");
        }

        public override void DidEnterBackground(UIApplication application)
        {
            IosStartupDiagnostics.Log("AppDelegate.DidEnterBackground.");
        }

        public override void WillEnterForeground(UIApplication application)
        {
            IosStartupDiagnostics.Log("AppDelegate.WillEnterForeground.");
        }

        public override void WillTerminate(UIApplication application)
        {
            IosStartupDiagnostics.Log("AppDelegate.WillTerminate.");
        }
    }
}
