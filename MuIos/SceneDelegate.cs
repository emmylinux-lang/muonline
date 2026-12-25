using System;
using Foundation;
using UIKit;

namespace MuIos
{
    [Register("SceneDelegate")]
    [Preserve(AllMembers = true)]
    public class SceneDelegate : UIWindowSceneDelegate
    {
        public override UIWindow Window { get; set; }

        static SceneDelegate()
        {
            IosStartupDiagnostics.Log("SceneDelegate static ctor entered.");
        }

        public SceneDelegate()
        {
            IosStartupDiagnostics.Log("SceneDelegate instance ctor entered.");
        }

        public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
        {
            IosStartupDiagnostics.Log($"SceneDelegate.WillConnect entered (sceneType={scene?.GetType().Name}, role={session?.Role}).");
            try
            {
                if (scene is UIWindowScene windowScene)
                {
                    IosStartupDiagnostics.Log($"WindowScene bounds={windowScene.CoordinateSpace.Bounds}, interfaceOrientation={windowScene.InterfaceOrientation}.");

                    // Start MonoGame now that a UIWindowScene is available (iOS 15+ / 27.2 UIScene lifecycle).
                    Program.RunGame();

                    // Bind MonoGame's created UIWindow to this UIWindowScene.
                    UIWindow gameWindow = null;
                    var game = Program.CurrentGame;
                    if (game != null)
                    {
                        if (game.Services.GetService(typeof(UIWindow)) is UIWindow svcWindow)
                            gameWindow = svcWindow;
                        else if (game.Services.GetService(typeof(UIViewController)) is UIViewController svcVc && svcVc.View?.Window != null)
                            gameWindow = svcVc.View.Window;
                    }

                    if (gameWindow == null)
                    {
                        foreach (var candidate in windowScene.Windows)
                        {
                            if (candidate != null)
                            {
                                gameWindow = candidate;
                                break;
                            }
                        }
                    }

                    if (gameWindow == null)
                    {
#pragma warning disable CA1422, CS0618
                        var legacyWindows = UIApplication.SharedApplication.Windows;
#pragma warning restore CA1422, CS0618
                        if (legacyWindows != null)
                        {
                            foreach (var candidate in legacyWindows)
                            {
                                if (candidate != null)
                                {
                                    gameWindow = candidate;
                                    IosStartupDiagnostics.Log($"Found MonoGame UIWindow via UIApplication.SharedApplication.Windows fallback.");
                                    break;
                                }
                            }
                        }
                    }

                    if (gameWindow != null)
                    {
                        if (gameWindow.WindowScene != windowScene)
                            gameWindow.WindowScene = windowScene;
                        gameWindow.Frame = windowScene.CoordinateSpace.Bounds;
                        Window = gameWindow;
                        gameWindow.MakeKeyAndVisible();
                        var gd = game?.GraphicsDevice;
                        IosStartupDiagnostics.Log(
                            $"Attached MonoGame UIWindow to UIWindowScene. Frame={gameWindow.Frame}, " +
                            $"RootVC={gameWindow.RootViewController?.GetType().Name ?? "null"}, " +
                            $"GraphicsDevice={(gd != null ? "ok" : "NULL")}, " +
                            $"Viewport={gd?.Viewport.Width}x{gd?.Viewport.Height}, " +
                            $"Profile={gd?.GraphicsProfile}, " +
                            $"CurrentScene={game?.ActiveScene?.GetType().Name ?? "null"}");
                    }
                    else
                    {
                        IosStartupDiagnostics.Log("WARNING: MonoGame UIWindow not found during SceneDelegate.WillConnect.");
                    }
                }
            }
            catch (Exception ex)
            {
                IosStartupDiagnostics.LogException("SceneDelegate.WillConnect", ex);
            }
        }

        public override void DidDisconnect(UIScene scene)
        {
            IosStartupDiagnostics.Log("SceneDelegate.DidDisconnect.");
        }

        public override void DidBecomeActive(UIScene scene)
        {
            IosStartupDiagnostics.Log($"SceneDelegate.DidBecomeActive (hasWindow={Window != null}, currentGame={Program.CurrentGame != null}).");
            if (Program.CurrentGame == null)
            {
                IosStartupDiagnostics.Log("SceneDelegate.DidBecomeActive: CurrentGame is null, attempting Program.RunGame().");
                Program.RunGame();
            }
        }

        public override void WillResignActive(UIScene scene)
        {
            IosStartupDiagnostics.Log("SceneDelegate.WillResignActive.");
        }

        public override void WillEnterForeground(UIScene scene)
        {
            IosStartupDiagnostics.Log("SceneDelegate.WillEnterForeground.");
        }

        public override void DidEnterBackground(UIScene scene)
        {
            IosStartupDiagnostics.Log("SceneDelegate.DidEnterBackground.");
        }
    }
}

