using System;
using Foundation;
using UIKit;

namespace MuIos
{
    [Register("AppDelegate")]
    public class Program : UIApplicationDelegate
    {
        private static Client.Main.MuGame game;

        internal static void RunGame()
        {
            try
            {
                IosStartupDiagnostics.Log("MuGame creating...");
                game = new Client.Main.MuGame();
                IosStartupDiagnostics.Log("MuGame created, calling Run()...");
                game.Run();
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
            // writes Documents/startup.log (so the app is visible in the Files app) and hooks
            // up the global exception handlers.
            IosStartupDiagnostics.Initialize();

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
            IosStartupDiagnostics.Log("FinishedLaunching entered.");
            RunGame();
        }

        public override UISceneConfiguration GetConfiguration(UIApplication application, UISceneSession connectingSceneSession, UISceneConnectionOptions options)
        {
            var config = new UISceneConfiguration("Default Configuration", connectingSceneSession.Role);
            config.DelegateClass = new ObjCRuntime.Class(typeof(SceneDelegate));
            return config;
        }
    }
}

