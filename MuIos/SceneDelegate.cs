using System;
using Foundation;
using UIKit;

namespace MuIos
{
    [Register("SceneDelegate")]
    public class SceneDelegate : UIWindowSceneDelegate
    {
        public override UIWindow Window { get; set; }

        public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
        {
            IosStartupDiagnostics.Log($"SceneDelegate.WillConnect entered (sceneType={scene?.GetType().Name}).");
            try
            {
                if (scene is UIWindowScene windowScene)
                {
                    IosStartupDiagnostics.Log($"WindowScene bounds={windowScene.CoordinateSpace.Bounds}, interfaceOrientation={windowScene.InterfaceOrientation}.");

                    // Ensure MonoGame has started even if FinishedLaunching did not run or ran without a scene window.
                    Program.RunGame();

                    // Try to bind MonoGame's created UIWindow to this UIWindowScene (required under iOS UIScene lifecycle).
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

                    if (gameWindow != null)
                    {
                        if (gameWindow.WindowScene != windowScene)
                            gameWindow.WindowScene = windowScene;
                        gameWindow.Frame = windowScene.CoordinateSpace.Bounds;
                        Window = gameWindow;
                        gameWindow.MakeKeyAndVisible();
                        IosStartupDiagnostics.Log($"Attached MonoGame UIWindow to UIWindowScene. Frame={gameWindow.Frame}, RootVC={gameWindow.RootViewController?.GetType().Name ?? "null"}");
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

        public override void DidBecomeActive(UIScene scene)
        {
            IosStartupDiagnostics.Log("SceneDelegate.DidBecomeActive.");
        }

        public override void DidEnterBackground(UIScene scene)
        {
            IosStartupDiagnostics.Log("SceneDelegate.DidEnterBackground.");
        }
    }
}
