using System;
using Foundation;
using UIKit;

namespace MuIos
{
    [Register("AppDelegate")]
    public class Program : UIApplicationDelegate
    {
        private static readonly object StartLock = new object();
        private static bool _gameStarted;
        private static Client.Main.MuGame _game;

        internal static Client.Main.MuGame CurrentGame => _game;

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
                IosStartupDiagnostics.Log("MuGame created, calling Run()...");
                _game.Run();
                IosStartupDiagnostics.Log("MuGame.Run() returned.");
            }
            catch (Exception ex)
            {
                IosStartupDiagnostics.LogException("Program.RunGame", ex);
                throw;
            }
        }

        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        static void Main(string[] args)
        {
            // Must run before MonoGame / Client.Main is initialized: creates Documents/Data,
            // writes Documents/startup.log (so the app is visible in the Files app), copies
            // default appsettings.json, redirects Console/Trace, and hooks global exception handlers.
            IosStartupDiagnostics.Initialize();

            Client.Main.MuGame.DiagnosticLog = IosStartupDiagnostics.Log;
            Client.Main.MuGame.DiagnosticException = IosStartupDiagnostics.LogException;

            IosStartupDiagnostics.Log("Program.Main: calling UIApplication.Main...");
            try
            {
                UIApplication.Main(args, null, typeof(Program));
            }
            catch (Exception ex)
            {
                IosStartupDiagnostics.LogException("Program.Main", ex);
                throw;
            }
        }

        public override void FinishedLaunching(UIApplication app)
        {
            IosStartupDiagnostics.Log("AppDelegate.FinishedLaunching entered.");
            RunGame();
        }

        public override UISceneConfiguration GetConfiguration(UIApplication application, UISceneSession connectingSceneSession, UISceneConnectionOptions options)
        {
            IosStartupDiagnostics.Log($"AppDelegate.GetConfiguration entered (role={connectingSceneSession?.Role}).");
            var config = new UISceneConfiguration("Default Configuration", connectingSceneSession.Role);
            config.DelegateClass = new ObjCRuntime.Class(typeof(SceneDelegate));
            return config;
        }

        public override void OnActivated(UIApplication application)
        {
            IosStartupDiagnostics.Log("AppDelegate.OnActivated.");
        }

        public override void WillTerminate(UIApplication application)
        {
            IosStartupDiagnostics.Log("AppDelegate.WillTerminate.");
        }
    }
}

