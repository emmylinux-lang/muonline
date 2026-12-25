using System;
using Client.Main.Controllers;
using Client.Main.Models;
using Client.Main.Objects.Player;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace Client.Main.Controls.UI.Mobile
{
    /// <summary>
    /// Multi-touch virtual joystick control for mobile platforms (iOS/Android).
    /// Procedurally creates and caches circle/arrow textures once to avoid per-frame allocations.
    /// </summary>
    public sealed class VirtualJoystickControl : GameControl
    {
        private const float DeadZone = 0.13f;
        private const float OuterRadius = 78f;
        private const float KnobRadius = 30f;
        private const float HitRadius = OuterRadius * 1.25f;
        private const float SafeMarginLeft = 56f;
        private const float SafeMarginBottom = 56f;

        private const int BaseTextureSize = 192;
        private const int KnobTextureSize = 84;

        private static Texture2D _cachedBaseTexture;
        private static Texture2D _cachedKnobTexture;
        private static GraphicsDevice _cachedGraphicsDevice;

        private int? _activeTouchId;
        private bool _activeMouseFallback;
        private bool _prevMouseLeftDown;
        private Vector2 _knobOffset;
        private bool _lastTouchStartedInside;

        // Temporary debug overlay state
        private int _debugTouchCount;
        private Vector2 _debugPtrVirtual;

        /// <summary>
        /// Normalized movement direction in virtual UI space (+X right, -Y up).
        /// Returns <see cref="Vector2.Zero"/> when inside the deadzone or inactive.
        /// </summary>
        public Vector2 Direction { get; private set; }

        /// <summary>
        /// True while a finger or fallback pointer is actively captured by this joystick.
        /// </summary>
        public bool IsActive => _activeTouchId.HasValue || _activeMouseFallback;

        /// <summary>
        /// The active touch pointer ID owned by this joystick, if any.
        /// </summary>
        public int? ActiveTouchId => _activeTouchId;

        /// <summary>
        /// True if any touch/pointer this frame started inside the joystick hit area or is currently owned by it.
        /// </summary>
        public bool IsConsumingInput => _activeTouchId.HasValue || _activeMouseFallback || _lastTouchStartedInside;

        public Vector2 CenterVirtual
        {
            get
            {
                float x = SafeMarginLeft + OuterRadius;
                float y = UiScaler.VirtualSize.Y - SafeMarginBottom - OuterRadius;
                return new Vector2(x, y);
            }
        }

        public static bool IsSupportedPlatform => OperatingSystem.IsIOS() || OperatingSystem.IsAndroid();

        public VirtualJoystickControl()
        {
            Interactive = true;
            Visible = IsSupportedPlatform;
            UpdateBounds();
        }

        private void UpdateBounds()
        {
            Vector2 center = CenterVirtual;
            int size = (int)MathF.Ceiling(OuterRadius * 2f);
            X = (int)MathF.Round(center.X - OuterRadius);
            Y = (int)MathF.Round(center.Y - OuterRadius);
            ViewSize = new Point(size, size);
        }

        /// <summary>
        /// Returns true if the given virtual UI coordinate falls within the joystick touch area.
        /// </summary>
        public bool IsPointInside(Vector2 virtualPoint)
        {
            return IsPointInside(virtualPoint, CenterVirtual);
        }

        private static bool IsPointInside(Vector2 virtualPoint, Vector2 center)
        {
            return Vector2.DistanceSquared(virtualPoint, center) <= HitRadius * HitRadius;
        }

        /// <summary>
        /// Converts a raw touch/display coordinate into virtual UI coordinates matching <see cref="UiScaler.SpriteTransform"/>.
        /// Normalizes TouchPanel.DisplayWidth/Height to BackBufferWidth/Height when Retina/content scaling differs.
        /// </summary>
        public static Vector2 ScreenToVirtual(Vector2 screenPoint)
        {
            Vector2 backBufferPoint = screenPoint;
            var device = GraphicsManager.Instance?.GraphicsDevice;
            if (device != null && !device.IsDisposed)
            {
                int bbW = device.PresentationParameters.BackBufferWidth;
                int bbH = device.PresentationParameters.BackBufferHeight;
                int dispW = TouchPanel.DisplayWidth;
                int dispH = TouchPanel.DisplayHeight;

                if (dispW > 0 && dispH > 0 && bbW > 0 && bbH > 0 && (dispW != bbW || dispH != bbH))
                {
                    backBufferPoint = new Vector2(
                        screenPoint.X * ((float)bbW / dispW),
                        screenPoint.Y * ((float)bbH / dispH));
                }
            }

            return UiScaler.ToVirtual(backBufferPoint);
        }

        /// <summary>
        /// Updates multi-touch state using <see cref="TouchPanel.GetState"/> and tracks the owning <see cref="TouchLocation.Id"/>.
        /// </summary>
        public void ProcessTouchInput()
        {
            _lastTouchStartedInside = false;

            if (!Visible || !IsSupportedPlatform)
            {
                Reset();
                return;
            }

            UpdateBounds();

            TouchCollection touches = TouchPanel.GetState();
            _debugTouchCount = touches.Count;
            Vector2 center = CenterVirtual;

            MouseState mouse = Mouse.GetState();
            bool mouseLeftDown = mouse.LeftButton == ButtonState.Pressed;
            Vector2 mouseVirtual = ScreenToVirtual(new Vector2(mouse.X, mouse.Y));
            if (mouse.X == 0 && mouse.Y == 0 && MuGame.Instance != null)
            {
                Point uiPos = MuGame.Instance.UiMousePosition;
                if (uiPos.X != 0 || uiPos.Y != 0)
                    mouseVirtual = new Vector2(uiPos.X, uiPos.Y);
            }

            if (touches.Count > 0)
            {
                // Multi-touch takes priority: release any mouse fallback immediately.
                _activeMouseFallback = false;
                _debugPtrVirtual = ScreenToVirtual(touches[0].Position);

                if (_activeTouchId.HasValue)
                {
                    bool foundActive = false;
                    for (int i = 0; i < touches.Count; i++)
                    {
                        TouchLocation touch = touches[i];
                        if (touch.Id != _activeTouchId.Value)
                            continue;

                        if (touch.State == TouchLocationState.Pressed || touch.State == TouchLocationState.Moved)
                        {
                            foundActive = true;
                            Vector2 virtualPos = ScreenToVirtual(touch.Position);
                            _debugPtrVirtual = virtualPos;
                            ApplyOffset(virtualPos - center);
                        }
                        break;
                    }

                    if (!foundActive)
                    {
                        ReleaseTouch();
                    }
                }
                else
                {
                    for (int i = 0; i < touches.Count; i++)
                    {
                        TouchLocation touch = touches[i];
                        if (touch.State != TouchLocationState.Pressed && touch.State != TouchLocationState.Moved)
                            continue;

                        Vector2 virtualPos = ScreenToVirtual(touch.Position);
                        if (IsPointInside(virtualPos, center))
                        {
                            _activeTouchId = touch.Id;
                            _lastTouchStartedInside = true;
                            _debugPtrVirtual = virtualPos;
                            ApplyOffset(virtualPos - center);
                            break;
                        }
                    }
                }
            }
            else
            {
                // Release stale touch ID if TouchPanel emptied.
                if (_activeTouchId.HasValue)
                    ReleaseTouch();

                _debugPtrVirtual = mouseVirtual;

                // Single-finger fallback via Mouse.GetState() / UiMousePosition when TouchPanel reports 0 touches.
                if (_activeMouseFallback)
                {
                    if (mouseLeftDown)
                    {
                        ApplyOffset(mouseVirtual - center);
                    }
                    else
                    {
                        ReleaseTouch();
                    }
                }
                else if (mouseLeftDown && !_prevMouseLeftDown && IsPointInside(mouseVirtual, center))
                {
                    _activeMouseFallback = true;
                    _lastTouchStartedInside = true;
                    ApplyOffset(mouseVirtual - center);
                }
            }

            _prevMouseLeftDown = mouseLeftDown;

            // Keep IsMouseOver in sync so BaseScene treats active/hovered joystick as consuming pointer input.
            IsMouseOver = IsActive || _lastTouchStartedInside || IsPointInside(mouseVirtual, center);
        }

        /// <summary>
        /// Returns true if the given raw screen coordinate should be blocked from triggering world tap-to-move.
        /// </summary>
        public bool ShouldConsumeScreenPoint(Vector2 screenPoint)
        {
            if (!Visible || !IsSupportedPlatform)
                return false;

            if (IsActive || _lastTouchStartedInside)
                return true;

            return IsPointInside(ScreenToVirtual(screenPoint));
        }

        public void Reset()
        {
            _activeTouchId = null;
            _activeMouseFallback = false;
            _prevMouseLeftDown = false;
            _lastTouchStartedInside = false;
            _knobOffset = Vector2.Zero;
            Direction = Vector2.Zero;
            IsMouseOver = false;
        }

        private void ReleaseTouch()
        {
            _activeTouchId = null;
            _activeMouseFallback = false;
            _knobOffset = Vector2.Zero;
            Direction = Vector2.Zero;
        }

        private void ApplyOffset(Vector2 rawOffset)
        {
            float distance = rawOffset.Length();
            if (distance > OuterRadius)
            {
                rawOffset *= OuterRadius / distance;
                distance = OuterRadius;
            }

            _knobOffset = rawOffset;

            float normalizedDist = distance / OuterRadius;
            if (normalizedDist < DeadZone)
            {
                Direction = Vector2.Zero;
                return;
            }

            float rescaled = (normalizedDist - DeadZone) / (1f - DeadZone);
            Vector2 dir = rawOffset / distance;
            Direction = dir * Math.Clamp(rescaled, 0f, 1f);
        }

        public override void Update(GameTime gameTime)
        {
            if (!Visible || !IsSupportedPlatform)
                return;

            // Smoothly ease knob back to center when released.
            if (!IsActive && _knobOffset.LengthSquared() > 0.01f)
            {
                float dt = MathF.Min(MathF.Max((float)gameTime.ElapsedGameTime.TotalSeconds, 0f), 0.1f);
                float lerp = Math.Clamp(16f * dt, 0f, 1f);
                _knobOffset = Vector2.Lerp(_knobOffset, Vector2.Zero, lerp);
                if (_knobOffset.LengthSquared() <= 0.25f)
                    _knobOffset = Vector2.Zero;
            }

            base.Update(gameTime);
            if (IsActive || _lastTouchStartedInside)
                IsMouseOver = true;
        }

        public override void Draw(GameTime gameTime)
        {
            if (!Visible || !IsSupportedPlatform)
                return;

            GraphicsDevice device = GraphicsManager.Instance.GraphicsDevice;
            if (device == null || device.IsDisposed)
                return;

            EnsureTextures(device);

            SpriteBatch sb = GraphicsManager.Instance.Sprite;
            Vector2 center = CenterVirtual;

            bool active = IsActive;
            float baseAlpha = active ? 0.90f : 0.62f;
            var baseRect = new Rectangle(
                (int)MathF.Round(center.X - OuterRadius),
                (int)MathF.Round(center.Y - OuterRadius),
                (int)MathF.Round(OuterRadius * 2f),
                (int)MathF.Round(OuterRadius * 2f));

            Vector2 knobCenter = center + _knobOffset;
            var knobRect = new Rectangle(
                (int)MathF.Round(knobCenter.X - KnobRadius),
                (int)MathF.Round(knobCenter.Y - KnobRadius),
                (int)MathF.Round(KnobRadius * 2f),
                (int)MathF.Round(KnobRadius * 2f));

            sb.Draw(_cachedBaseTexture, baseRect, Color.White * baseAlpha);
            sb.Draw(_cachedKnobTexture, knobRect, Color.White * (active ? 0.95f : 0.78f));

            // Temporary 1-line debug overlay above joystick (remove after iOS verification).
            DrawDebugLine(sb, center);
        }

        private void DrawDebugLine(SpriteBatch sb, Vector2 center)
        {
            SpriteFont font = GraphicsManager.Instance.Font;
            if (font == null)
                return;

            string actStr = "-";
            float playSpd = 0f;
            float animFrame = 0f;
            int numKeys = 0;
            float moveSpd = 0f;
            int lockFlag = 0;
            if (Scene is Client.Main.Scenes.GameScene gs && gs.Hero is PlayerObject hero)
            {
                actStr = ((PlayerAction)hero.CurrentAction).ToString();
                animFrame = hero.CurrentAnimationFrame;
                moveSpd = hero.MoveSpeed * hero.ActiveMoveSpeedMultiplier;
                if (hero.Model?.Actions is { Length: > 0 } actions)
                {
                    int idx = Math.Clamp((int)hero.CurrentAction, 0, actions.Length - 1);
                    var action = actions[idx];
                    if (action != null)
                    {
                        playSpd = action.PlaySpeed;
                        numKeys = action.NumAnimationKeys;
                        lockFlag = action.LockPositions ? 1 : 0;
                    }
                }
            }

            string text = $"act={actStr} spd={playSpd:F2} f={animFrame:F1}/{numKeys} mv={moveSpd:F0} lock={lockFlag}";
            const float scale = 0.45f;
            Vector2 size = font.MeasureString(text) * scale;
            Vector2 pos = new Vector2(MathF.Max(8f, center.X - OuterRadius), MathF.Max(4f, center.Y - OuterRadius - size.Y - 6f));

            Texture2D pixel = GraphicsManager.Instance.Pixel;
            if (pixel != null)
            {
                var bgRect = new Rectangle((int)pos.X - 4, (int)pos.Y - 2, (int)size.X + 8, (int)size.Y + 4);
                sb.Draw(pixel, bgRect, Color.Black * 0.65f);
            }

            sb.DrawString(font, text, pos, Color.Yellow, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private static void EnsureTextures(GraphicsDevice device)
        {
            if (_cachedGraphicsDevice == device &&
                _cachedBaseTexture != null && !_cachedBaseTexture.IsDisposed &&
                _cachedKnobTexture != null && !_cachedKnobTexture.IsDisposed)
            {
                return;
            }

            _cachedBaseTexture?.Dispose();
            _cachedKnobTexture?.Dispose();

            _cachedBaseTexture = CreateBaseTexture(device, BaseTextureSize);
            _cachedKnobTexture = CreateKnobTexture(device, KnobTextureSize);
            _cachedGraphicsDevice = device;
        }

        private static Texture2D CreateBaseTexture(GraphicsDevice device, int size)
        {
            var texture = new Texture2D(device, size, size, false, SurfaceFormat.Color);
            var pixels = new Color[size * size];

            float half = (size - 1) * 0.5f;
            float outerR = size * 0.48f;
            float ringThickness = size * 0.025f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    float dist = MathF.Sqrt(dx * dx + dy * dy);

                    if (dist > outerR + 1.5f)
                    {
                        pixels[y * size + x] = Color.Transparent;
                        continue;
                    }

                    // Soft anti-aliased outer edge
                    float edgeAlpha = Math.Clamp(outerR + 1.0f - dist, 0f, 1f);

                    // Translucent dark circle fill
                    float fillA = 0.40f * edgeAlpha;
                    byte r = 18;
                    byte g = 20;
                    byte b = 26;
                    byte a = (byte)(fillA * 255f);

                    // Crisp outer border ring (warm subtle gold/slate)
                    if (dist >= outerR - ringThickness)
                    {
                        float ringFactor = 1f - Math.Clamp((outerR - dist) / ringThickness, 0f, 1f);
                        r = (byte)MathHelper.Lerp(180f, 212f, ringFactor);
                        g = (byte)MathHelper.Lerp(155f, 175f, ringFactor);
                        b = (byte)MathHelper.Lerp(95f, 85f, ringFactor);
                        a = (byte)(Math.Clamp(0.70f * edgeAlpha, 0f, 1f) * 255f);
                    }
                    else
                    {
                        // Four subtle directional arrow triangles inside the ring
                        float normX = dx / outerR;
                        float normY = dy / outerR;
                        if (IsInsideDirectionArrow(normX, normY))
                        {
                            r = 228;
                            g = 202;
                            b = 132;
                            a = (byte)(0.68f * 255f);
                        }
                    }

                    pixels[y * size + x] = new Color(r, g, b, a);
                }
            }

            texture.SetData(pixels);
            return texture;
        }

        private static bool IsInsideDirectionArrow(float nx, float ny)
        {
            const float tip = 0.84f;
            const float basePos = 0.67f;
            const float halfWidth = 0.11f;

            // Up
            if (ny <= -basePos && ny >= -tip)
            {
                float t = (-ny - basePos) / (tip - basePos);
                if (MathF.Abs(nx) <= halfWidth * (1f - t)) return true;
            }
            // Down
            if (ny >= basePos && ny <= tip)
            {
                float t = (ny - basePos) / (tip - basePos);
                if (MathF.Abs(nx) <= halfWidth * (1f - t)) return true;
            }
            // Left
            if (nx <= -basePos && nx >= -tip)
            {
                float t = (-nx - basePos) / (tip - basePos);
                if (MathF.Abs(ny) <= halfWidth * (1f - t)) return true;
            }
            // Right
            if (nx >= basePos && nx <= tip)
            {
                float t = (nx - basePos) / (tip - basePos);
                if (MathF.Abs(ny) <= halfWidth * (1f - t)) return true;
            }

            return false;
        }

        private static Texture2D CreateKnobTexture(GraphicsDevice device, int size)
        {
            var texture = new Texture2D(device, size, size, false, SurfaceFormat.Color);
            var pixels = new Color[size * size];

            float half = (size - 1) * 0.5f;
            float radius = size * 0.46f;
            float border = size * 0.055f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    float dist = MathF.Sqrt(dx * dx + dy * dy);

                    if (dist > radius + 1.5f)
                    {
                        pixels[y * size + x] = Color.Transparent;
                        continue;
                    }

                    float edgeAlpha = Math.Clamp(radius + 1.0f - dist, 0f, 1f);
                    float radial = Math.Clamp(dist / radius, 0f, 1f);

                    if (dist >= radius - border)
                    {
                        // Warm gold knob rim
                        pixels[y * size + x] = new Color(
                            (byte)212,
                            (byte)175,
                            (byte)85,
                            (byte)(0.92f * edgeAlpha * 255f));
                    }
                    else
                    {
                        // Soft raised inner disc
                        float shade = 1f - radial * 0.35f;
                        byte r = (byte)(235f * shade);
                        byte g = (byte)(228f * shade);
                        byte b = (byte)(210f * shade);
                        byte a = (byte)(0.78f * edgeAlpha * 255f);
                        pixels[y * size + x] = new Color(r, g, b, a);
                    }
                }
            }

            texture.SetData(pixels);
            return texture;
        }
    }
}
