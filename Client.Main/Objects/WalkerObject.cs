using Client.Main.Controllers;
using Client.Main.Controls;
using Client.Main.Core.Utilities;
using Client.Main.Graphics;
using Client.Main.Models;
using Client.Main.Objects.Monsters;
using Client.Main.Objects.Player;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Client.Main.Objects
{
    public abstract class WalkerObject : ModelObject
    {
        protected override bool RequiresPerFrameAnimation => true;

        // Fields: rotation and movement
        private Vector3 _targetAngle;
        private Direction _direction;
        private Vector2 _location;
        protected Queue<Vector2> _currentPath;   // FIFO – cheaper removal than List.RemoveAt(0)
        private uint _moveRequestVersion;
        private bool _isPathPending;

        // Camera control
        private float _currentCameraDistance = Constants.DEFAULT_CAMERA_DISTANCE;
        private float _targetCameraDistance = Constants.DEFAULT_CAMERA_DISTANCE;
        private const float _minCameraDistance = Constants.MIN_CAMERA_DISTANCE;
        private const float _maxCameraDistance = Constants.MAX_CAMERA_DISTANCE;
        private const float _zoomSpeed = Constants.ZOOM_SPEED;
        private int _previousScrollValue;
        bool _mouseScroolToZoom = true;
        public bool MouseScroolToZoom
        {
            get => _mouseScroolToZoom;
            set => _mouseScroolToZoom = value;
        }

        // Camera rotation
        private float _cameraYaw = Constants.CAMERA_YAW;
        private float _cameraPitch = Constants.CAMERA_PITCH;
        private const float _rotationSensitivity = Constants.ROTATION_SENSITIVITY;
        private bool _isRotating;
        private bool _wasRotating;

        // Default camera angles
        private const float _defaultCameraDistance = Constants.DEFAULT_CAMERA_DISTANCE;
        private static readonly float _defaultCameraPitch = Constants.DEFAULT_CAMERA_PITCH;
        private static readonly float _defaultCameraYaw = Constants.DEFAULT_CAMERA_YAW;

        // Rotation limits
        private static readonly float _maxPitch = Constants.MAX_PITCH;
        private static readonly float _minPitch = Constants.MIN_PITCH;

        private const float RotationSpeed = 10f;
        private int _previousActionForSound = -1;
        private bool _serverControlledAnimation = false;

        // Properties
        public bool IsMainWalker => World is WalkableWorldControl walkableWorld && walkableWorld.Walker == this;

        public Vector2 Location
        {
            get => _location;
            set => OnLocationChanged(_location, value);
        }

        public float ExtraHeight { get; set; }

        public Direction Direction
        {
            get => _direction;
            set
            {
                if (_direction != value)
                {
                    _direction = value;
                    OnDirectionChanged();
                }
            }
        }

        public Vector3 TargetPosition
        {
            get
            {
                var x = Location.X * Constants.TERRAIN_SCALE + 0.5f * Constants.TERRAIN_SCALE;
                var y = Location.Y * Constants.TERRAIN_SCALE + 0.5f * Constants.TERRAIN_SCALE;
                var z = World is null ? 0 : World.Terrain.RequestTerrainHeight(x, y);
                return new Vector3(x, y, z);
            }
        }

        public Vector3 MoveTargetPosition { get; set; }
        public float MoveSpeed { get; set; } = Constants.MOVE_SPEED;
        public bool IsMoving => Vector3.DistanceSquared(MoveTargetPosition, TargetPosition) > 0.01f;
        public new ushort NetworkId { get; set; }

        public ushort idanim = 0;

        // Public Methods
        protected readonly AnimationController _animationController;

        public bool IsOneShotPlaying => _animationController?.IsOneShotPlaying ?? false;

        public bool IsAttackOrSkillAnimationPlaying()
        {
            if (!IsOneShotPlaying)
                return false;

            var type = _animationController.GetAnimationType((ushort)CurrentAction);
            return type == AnimationType.Attack || type == AnimationType.Skill;
        }

        internal void NotifyOneShotAnimationCompleted()
        {
            _animationController.NotifyAnimationCompleted();
        }

        protected WalkerObject()
        {
            _animationController = new AnimationController(this);
            UseSunLight = false; // Characters (players/NPCs/monsters) rely on dynamic lights only, no sun-tint
            RenderShadow = true; // All walkers (players, NPCs, monsters) should cast shadows
            BoundingBoxLocal = new BoundingBox(new Vector3(-40, -40, 0), new Vector3(40, 40, 180));
        }

        public new virtual async Task Load()
        {
            MoveTargetPosition = Vector3.Zero;
            _previousScrollValue = MuGame.Instance.Mouse.ScrollWheelValue;
            _cameraYaw = _defaultCameraYaw;
            _cameraPitch = _defaultCameraPitch;

            await base.Load();
        }

        public void Reset()
        {
            _isPathPending = false;
            _moveRequestVersion++;
            _currentPath = null;
            MoveTargetPosition = Vector3.Zero;
            _movementIntent = false;

            // Reset animation state to clear any stuck death animations
            _animationController?.Reset();
        }

        /// <summary>
        /// Immediately stops any ongoing movement for this walker.
        /// Clears the current path and locks the movement target to the
        /// current world position so the object stays exactly where it is.
        /// The logical <see cref="Location"/> is also synchronized without
        /// triggering direction changes.
        /// </summary>
        public void StopMovement()
        {
            _isPathPending = false;
            _moveRequestVersion++;
            _currentPath?.Clear();
            _currentPath = null;
            _movementIntent = false;
            _isJoystickControlled = false;

            // Freeze the object at its current rendered XY position on raw terrain Z
            // so IsMoving compares like-for-like heights with TargetPosition.
            float terrainZ = World?.Terrain?.RequestTerrainHeight(Position.X, Position.Y) ?? Position.Z;
            MoveTargetPosition = new Vector3(Position.X, Position.Y, terrainZ);

            // Update the logical tile position without invoking OnLocationChanged
            _location = new Vector2(
                (int)(Position.X / Constants.TERRAIN_SCALE),
                (int)(Position.Y / Constants.TERRAIN_SCALE));

            // Align target angle with current rotation to prevent snapping
            _targetAngle = Angle;
        }

        public float ActiveMoveSpeedMultiplier { get; protected set; } = 1f;

        /// <summary>
        /// Moves the walker continuously along a world-space XY direction with separate X/Y wall sliding.
        /// Cancels any active tap-to-move pathfinding to prevent rubber-banding.
        /// </summary>
        public void MoveWithDirection(Vector2 worldDirection, float magnitude, GameTime gameTime, WorldControl world)
        {
            if (world == null || !this.IsAlive())
                return;

            if (IsMainWalker && MuGame.Network?.GetCharacterState()?.IsTeleporting == true)
                return;

            float dirLenSq = worldDirection.LengthSquared();
            if (dirLenSq <= 0.0001f || magnitude <= 0f)
            {
                EndJoystickMovement();
                return;
            }

            Vector2 dir = worldDirection / MathF.Sqrt(dirLenSq);
            float clampedMagnitude = Math.Clamp(magnitude, 0f, 1f);

            // Cancel any pending/queued tap-to-move pathfinding so joystick never fights old clicks.
            _isPathPending = false;
            _moveRequestVersion++;
            if (_currentPath != null && _currentPath.Count > 0)
                _currentPath.Clear();
            _currentPath = null;

            _isJoystickControlled = true;
            _movementIntent = true;
            ActiveMoveSpeedMultiplier = clampedMagnitude;

            if (this is PlayerObject player)
                player.OnPlayerMoved();

            // Smooth facing rotation via _targetAngle interpolation in UpdatePosition.
            UpdateFacingFromVector(dir);

            if (MoveTargetPosition == Vector3.Zero)
                MoveTargetPosition = TargetPosition;

            float deltaTime = MathF.Min(MathF.Max((float)gameTime.ElapsedGameTime.TotalSeconds, 0f), 0.1f);
            float step = MoveSpeed * clampedMagnitude * deltaTime;

            float curX = MoveTargetPosition.X;
            float curY = MoveTargetPosition.Y;
            float dx = dir.X * step;
            float dy = dir.Y * step;

            float nextX = curX;
            float nextY = curY;

            // Separate X and Y walkability checks for smooth wall sliding.
            if (IsWorldPointWalkable(world, curX + dx, curY + dy))
            {
                nextX = curX + dx;
                nextY = curY + dy;
            }
            else if (MathF.Abs(dx) > 0.0001f && IsWorldPointWalkable(world, curX + dx, curY))
            {
                nextX = curX + dx;
            }
            else if (MathF.Abs(dy) > 0.0001f && IsWorldPointWalkable(world, curX, curY + dy))
            {
                nextY = curY + dy;
            }

            float terrainZ = world.Terrain.RequestTerrainHeight(nextX, nextY);
            UpdateCameraPosition(new Vector3(nextX, nextY, terrainZ));

            int maxTile = Constants.TERRAIN_SIZE - 1;
            int prevTileX = Math.Clamp((int)_location.X, 0, maxTile);
            int prevTileY = Math.Clamp((int)_location.Y, 0, maxTile);
            int newTileX = Math.Clamp((int)(nextX / Constants.TERRAIN_SCALE), 0, maxTile);
            int newTileY = Math.Clamp((int)(nextY / Constants.TERRAIN_SCALE), 0, maxTile);

            if (newTileX != prevTileX || newTileY != prevTileY)
            {
                var prevPos = new Vector2(prevTileX, prevTileY);
                var newPos = new Vector2(newTileX, newTileY);
                _location = newPos;

                if (IsMainWalker && Math.Abs(newTileX - prevTileX) <= 1 && Math.Abs(newTileY - prevTileY) <= 1)
                {
                    var stepPath = new List<Vector2>(1) { newPos };
                    _ = Task.Run(() => SendWalkPathToServerAsync(stepPath, prevPos));
                }
            }
        }

        /// <summary>
        /// Stops continuous joystick movement cleanly so the walker transitions back to idle animation.
        /// </summary>
        public void EndJoystickMovement()
        {
            ActiveMoveSpeedMultiplier = 1f;

            if (!_isJoystickControlled)
                return;

            _isJoystickControlled = false;
            _movementIntent = false;

            float terrainZ = World?.Terrain?.RequestTerrainHeight(Position.X, Position.Y) ?? Position.Z;
            MoveTargetPosition = new Vector3(Position.X, Position.Y, terrainZ);
            _location = new Vector2(
                Math.Clamp((int)(Position.X / Constants.TERRAIN_SCALE), 0, Constants.TERRAIN_SIZE - 1),
                Math.Clamp((int)(Position.Y / Constants.TERRAIN_SCALE), 0, Constants.TERRAIN_SIZE - 1));
            _targetAngle = Angle;
        }

        private static bool IsWorldPointWalkable(WorldControl world, float worldX, float worldY)
        {
            float maxWorld = Constants.TERRAIN_SIZE * Constants.TERRAIN_SCALE - 1f;
            if (worldX < 0f || worldY < 0f || worldX > maxWorld || worldY > maxWorld)
                return false;

            int tileX = Math.Clamp((int)(worldX / Constants.TERRAIN_SCALE), 0, Constants.TERRAIN_SIZE - 1);
            int tileY = Math.Clamp((int)(worldY / Constants.TERRAIN_SCALE), 0, Constants.TERRAIN_SIZE - 1);
            return world.IsWalkable(new Vector2(tileX, tileY));
        }

        public void OnDirectionChanged()
        {
            if (World is WalkableWorldControl)
                _targetAngle = _direction.ToAngle();
            else
                Angle = _direction.ToAngle();
        }

        public override void Update(GameTime gameTime)
        {
            base.Update(gameTime);
            _animationController?.Update((float)gameTime.ElapsedGameTime.TotalSeconds);

            // --- animation test ---
            // if (IsMainWalker)
            // {
            //     KeyboardState currentKeyboardState = Keyboard.GetState();
            //     if (currentKeyboardState.IsKeyDown(Keys.A) && _previousKeyboardState_WalkerTest.IsKeyUp(Keys.A))
            //     {
            //         idanim += 1;
            //         Debug.WriteLine($"[WALKER_ANIM_TEST] Key 'A' pressed. Changing animation to ID: {idanim}");
            //         PlayAction((ushort)idanim);
            //     }

            //     if (currentKeyboardState.IsKeyDown(Keys.B) && _previousKeyboardState_WalkerTest.IsKeyUp(Keys.B)) 
            //     {
            //         idanim -= 1;
            //         Debug.WriteLine($"[WALKER_ANIM_TEST] Key 'A' pressed. Changing animation to ID: {idanim}");
            //         PlayAction((ushort)idanim);
            //     }
            //     _previousKeyboardState_WalkerTest = currentKeyboardState;
            // }
            // -----------------------------------------


            if (IsMainWalker)
                HandleMouseInput();

            BeforeUpdatePosition(gameTime);
            UpdatePosition(gameTime);

            // Animation handled centrally to preserve cross-action blending

            if (_currentPath != null && _currentPath.Count > 0 && !IsMoving)
            {
                var next = _currentPath.Dequeue();
                MoveTowards(next, gameTime);
            }

            if (CurrentAction != _previousActionForSound)
            {
                if (this is MonsterObject)
                {
                    // Monster-specific sound methods are called in PlayAction
                }
                _previousActionForSound = CurrentAction;
            }
        }

        /// <summary>
        /// Plays the specified action using the centralized animation controller.
        /// </summary>
        public void PlayAction(ushort actionIndex, bool fromServer = false)
        {
            // If we re-trigger a one-shot while already in the same action, restart it.
            // This avoids "stuck" or jittery attacks/skills at low FPS / packet bursts.
            if (_priorActionIndex == actionIndex)
            {
                var kind = _animationController.GetAnimationType(actionIndex);
                if (kind is AnimationType.Attack or AnimationType.Skill or AnimationType.Emote or AnimationType.Appear)
                {
                    _animTime = 0.0;
                }
            }

            _serverControlledAnimation = fromServer;
            _animationController?.PlayAnimation(actionIndex, fromServer);
        }

        // Overload for backward compatibility
        public void PlayAction(ushort actionIndex)
        {
            PlayAction(actionIndex, false);
        }

        public virtual void MoveTo(Vector2 targetLocation, bool sendToServer = true, bool usePathfinding = true)
        {
            if (World == null) return;

            if (targetLocation == Location)
                return;

            // Don't allow movement if player is dead
            if (!this.IsAlive()) return;

            // Don't allow movement while teleporting (waiting for server response)
            if (IsMainWalker && MuGame.Network?.GetCharacterState()?.IsTeleporting == true)
                return;

            _movementIntent = true;

            UpdateFacingFromVector(targetLocation - Location);

            if (this is PlayerObject player)
            {
                player.OnPlayerMoved();
            }

            Vector2 startPos = new Vector2((int)Location.X, (int)Location.Y);
            WorldControl currentWorld = World;
            uint requestVersion = 0;
            if (sendToServer && IsMainWalker)
            {
                requestVersion = ++_moveRequestVersion;
            }

            if (!usePathfinding)
            {
                _isPathPending = false;
                var path = Pathfinding.BuildDirectPath(startPos, targetLocation);
                ApplyPathOnMainThread(path, sendToServer, currentWorld, startPos, requestVersion);
                return;
            }

            _isPathPending = true;
            _ = Task.Run(() =>
            {
                List<Vector2> path = usePathfinding
                    ? Pathfinding.FindPath(startPos, targetLocation, currentWorld)
                    : Pathfinding.BuildDirectPath(startPos, targetLocation);

                // If no path was found for a remote object, fall back to a simple
                // straight-line path so that the character still moves visibly
                if ((path == null || path.Count == 0) && !sendToServer && usePathfinding)
                {
                    path = Pathfinding.BuildDirectPath(startPos, targetLocation);
                }

                MuGame.ScheduleOnMainThread(() =>
                {
                    ApplyPathOnMainThread(path, sendToServer, currentWorld, startPos, requestVersion);
                });
            });
        }

        protected void ApplyPathOnMainThread(List<Vector2> path, bool sendToServer, WorldControl expectedWorld, Vector2? pathStart = null, uint requestVersion = 0)
        {
            if (MuGame.Instance.ActiveScene?.World != expectedWorld || Status == GameControlStatus.Disposed)
            {
                _isPathPending = false;
                return;
            }

            if (sendToServer && IsMainWalker && requestVersion != 0 && requestVersion != _moveRequestVersion)
            {
                // Ignore stale async path results from older click requests.
                return;
            }

            _isPathPending = false;

            if (path == null || path.Count == 0)
            {
                _currentPath?.Clear();
                _movementIntent = false;
                return;
            }

            _currentPath = new Queue<Vector2>(path);

            UpdateFacingFromVector(path[0] - Location);

            if (sendToServer && IsMainWalker)
            {
                var start = pathStart ?? new Vector2((int)Location.X, (int)Location.Y);
                Task.Run(() => SendWalkPathToServerAsync(path, start));
            }
        }

        public void FaceTowards(Vector2 targetLocation, bool immediate = false)
        {
            UpdateFacingFromVector(targetLocation - Location, immediate);
        }

        private async Task SendWalkPathToServerAsync(List<Vector2> path, Vector2 startPos)
        {
            if (path == null || path.Count == 0) return;
            var net = MuGame.Network;
            if (net == null) return;

            byte startX = (byte)startPos.X;
            byte startY = (byte)startPos.Y;

            //    Function returning CLIENT CODE (0-7) according to MU Online documentation
            //    W=0, SW=1, S=2, SE=3, E=4, NE=5, N=6, NW=7
            static byte GetClientDirectionCode(Vector2 from, Vector2 to)
            {
                int dx = (int)(to.X - from.X); // Horizontal (X): left / right – works correctly
                int dy = (int)(to.Y - from.Y); // Vertical (Y): up / down – correction here

                return (dx, dy) switch
                {
                    (-1, 0) => 0,  // West
                    (-1, 1) => 1,  // South-West
                    (0, 1) => 2,  // South
                    (1, 1) => 3,  // South-East
                    (1, 0) => 4,  // East
                    (1, -1) => 5,  // North-East
                    (0, -1) => 6,  // North
                    (-1, -1) => 7,  // North-West
                    _ => 0xFF      // Invalid direction
                };
            }

            // stackalloc: no GC pressure for  ≤15-step MU packet
            Span<byte> clientDirs = stackalloc byte[15];
            int dirLen = 0;
            Vector2 currentPos = startPos;
            foreach (var step in path)
            {
                byte dirCode = GetClientDirectionCode(currentPos, step);
                if (dirCode > 7) break;
                clientDirs[dirLen++] = dirCode;
                currentPos = step;
                if (dirLen == 15) break;
            }
            if (dirLen == 0) return;

            var directionMap = MuGame.Network?.GetDirectionMap();
            Span<byte> serverDirs = stackalloc byte[dirLen];
            for (int i = 0; i < dirLen; i++)
            {
                byte cd = clientDirs[i];
                serverDirs[i] = directionMap != null && directionMap.TryGetValue(cd, out byte sd) ? sd : cd;
            }

            // Network API requires array – copy once, still cheaper than per-step List allocations
            await net.SendWalkRequestAsync(startX, startY, serverDirs.ToArray());
        }

        // Private Methods
        protected virtual void OnLocationChanged(Vector2 oldLocation, Vector2 newLocation)
        {
            if (oldLocation == newLocation) return;
            _location = new Vector2((int)newLocation.X, (int)newLocation.Y);

            if (oldLocation == Vector2.Zero)
                return;

            var oldX = oldLocation.X;
            var oldY = oldLocation.Y;
            var newX = newLocation.X;
            var newY = newLocation.Y;

            // Use helper that already maps delta → Direction enum
            Direction = DirectionExtensions.GetDirectionFromMovementDelta(
                            (int)(newLocation.X - oldLocation.X),
                            (int)(newLocation.Y - oldLocation.Y));
        }

        public void UpdatePosition(GameTime gameTime)
        {
            if (World is not WalkableWorldControl walkableWorld)
                return;

            UpdateMoveTargetPosition(gameTime);

            float worldExtraHeight = walkableWorld.ExtraHeight;
            float deltaTime = MathF.Min(MathF.Max((float)gameTime.ElapsedGameTime.TotalSeconds, 0f), 0.1f);
            _currentCameraDistance = MathHelper.Lerp(
                _currentCameraDistance,
                _targetCameraDistance,
                MathHelper.Clamp(_zoomSpeed * deltaTime, 0f, 1f));
            _currentCameraDistance = MathHelper.Clamp(
                _currentCameraDistance,
                _minCameraDistance,
                _maxCameraDistance);

            if (_targetAngle != Angle)
            {
                float deltaZ = MathHelper.WrapAngle(_targetAngle.Z - Angle.Z);
                float maxStep = RotationSpeed * deltaTime;
                float nextZ = MathF.Abs(deltaZ) <= maxStep
                    ? _targetAngle.Z
                    : MathHelper.WrapAngle(Angle.Z + MathHelper.Clamp(deltaZ, -maxStep, maxStep));

                Angle = new Vector3(_targetAngle.X, _targetAngle.Y, nextZ);
            }

            float heightScaleFactor = 0.5f;
            float terrainHeightAtMoveTarget = MoveTargetPosition.Z + worldExtraHeight + ExtraHeight;
            float desiredHeightOffset = heightScaleFactor * terrainHeightAtMoveTarget;
            float targetHeight = terrainHeightAtMoveTarget + desiredHeightOffset;

            float interpolationFactor = MathHelper.Clamp(25f * deltaTime, 0f, 1f);
            float newZ = MathHelper.Lerp(Position.Z, targetHeight, interpolationFactor);

            Position = new Vector3(MoveTargetPosition.X, MoveTargetPosition.Y, newZ);
        }


        private void UpdateMoveTargetPosition(GameTime time)
        {
            if (_isJoystickControlled)
                return;

            Vector3 targetPosition = TargetPosition;
            if (MoveTargetPosition == Vector3.Zero)
            {
                MoveTargetPosition = targetPosition;
                UpdateCameraPosition(MoveTargetPosition);
                return;
            }

            Vector3 toTarget = targetPosition - MoveTargetPosition;
            float distanceSq = toTarget.LengthSquared();
            if (distanceSq <= 0.01f)
            {
                MoveTargetPosition = targetPosition;
                if (!_isPathPending && (_currentPath == null || _currentPath.Count == 0))
                    _movementIntent = false;
                UpdateCameraPosition(MoveTargetPosition);
                return;
            }

            float distance = MathF.Sqrt(distanceSq);
            Vector3 direction = toTarget / distance;
            UpdateFacingFromVector(new Vector2(direction.X, direction.Y));

            float deltaTime = MathF.Min(MathF.Max((float)time.ElapsedGameTime.TotalSeconds, 0f), 0.1f);
            float moveDistance = MoveSpeed * deltaTime;

            if (moveDistance >= distance)
            {
                UpdateCameraPosition(targetPosition);
                if (!_isPathPending && (_currentPath == null || _currentPath.Count == 0))
                    _movementIntent = false;
            }
            else
            {
                UpdateCameraPosition(MoveTargetPosition + direction * moveDistance);
            }
        }

        private void UpdateCameraPosition(Vector3 position)
        {
            MoveTargetPosition = position;
            if (!IsMainWalker) return;

            float x = _currentCameraDistance * (float)Math.Cos(_cameraPitch) * (float)Math.Sin(_cameraYaw);
            float y = _currentCameraDistance * (float)Math.Cos(_cameraPitch) * (float)Math.Cos(_cameraYaw);
            float z = _currentCameraDistance * (float)Math.Sin(_cameraPitch);
            var cameraOffset = new Vector3(x, y, z);
            var cameraPosition = position + cameraOffset;

            Camera.Instance.FOV = 35 * Constants.FOV_SCALE;
            Camera.Instance.Position = cameraPosition;
            Camera.Instance.Target = position;
        }

        private void MoveTowards(Vector2 target, GameTime gameTime)
        {
            Location = target;

            if (this is MonsterObject monster)
            {
                // Check if a one-shot animation is currently playing
                if (_animationController?.IsOneShotPlaying == true)
                {
                    // Don't override the animation if a one-shot is playing
                    // Debug.WriteLine($"[WalkerObject] Monster one-shot animation is playing, not overriding with walk animation");
                    return;
                }

                const int MONSTER_ACTION_WALK = (int)MonsterActionType.Walk;
                int moveAction = MONSTER_ACTION_WALK;
                if (Model?.Actions?.Length > (int)MonsterActionType.Run &&
                    Model.Actions[(int)MonsterActionType.Run]?.NumAnimationKeys > 0)
                {
                    // Optionally choose run instead of walk here
                }

                if (CurrentAction != moveAction)
                {
                    // Debug.WriteLine($"[WalkerObject] Monster starting walk animation: {moveAction}");
                    PlayAction((byte)moveAction);
                }
            }
        }

        private void HandleMouseInput()
        {
            var mouseState = MuGame.Instance.Mouse;
            int currentScroll = mouseState.ScrollWheelValue;
            int scrollDiff = currentScroll - _previousScrollValue;
            if (scrollDiff != 0 && _mouseScroolToZoom)
            {
                float zoomChange = scrollDiff / 120f * 100f;
                _targetCameraDistance = MathHelper.Clamp(
                    _targetCameraDistance - zoomChange,
                    _minCameraDistance,
                    _maxCameraDistance);
            }
            _previousScrollValue = currentScroll;

            if (mouseState.MiddleButton == ButtonState.Pressed)
            {
                if (!_isRotating)
                {
                    _isRotating = true;
                    _wasRotating = false;
                }
                else
                {
                    var delta = (mouseState.Position - MuGame.Instance.PrevMouseState.Position).ToVector2();
                    if (delta.LengthSquared() > 0)
                    {
                        _cameraYaw -= delta.X * _rotationSensitivity;
                        _cameraPitch = MathHelper.Clamp(_cameraPitch - delta.Y * _rotationSensitivity, _minPitch, _maxPitch);
                        _cameraYaw = MathHelper.WrapAngle(_cameraYaw);
                        _wasRotating = true;
                    }
                }
            }
            else if (mouseState.MiddleButton == ButtonState.Released &&
                     MuGame.Instance.PrevMouseState.MiddleButton == ButtonState.Pressed)
            {
                if (!_wasRotating)
                {
                    _targetCameraDistance = _defaultCameraDistance;
                    _cameraYaw = _defaultCameraYaw;
                    _cameraPitch = _defaultCameraPitch;
                }
                _isRotating = false;
                _wasRotating = false;
            }
        }

        /// <summary>
        /// Hook for derived walkers to run logic after input but before position/rotation updates.
        /// </summary>
        protected virtual void BeforeUpdatePosition(GameTime gameTime)
        {
        }

        /// <summary>
        /// Sets a continuous facing angle (Z, in radians) without changing <see cref="Direction"/>.
        /// Useful for MU-like stand rotation behaviors which are not limited to 8 directions.
        /// </summary>
        protected void SetFacingAngleZ(float angleZ, bool immediate = false)
        {
            angleZ = MathHelper.WrapAngle(angleZ);
            _targetAngle = new Vector3(_targetAngle.X, _targetAngle.Y, angleZ);

            if (immediate)
            {
                Angle = new Vector3(Angle.X, Angle.Y, angleZ);
            }
        }

        private void UpdateFacingFromVector(Vector2 direction, bool immediate = false)
        {
            if (direction.LengthSquared() <= 0.0001f) return;

            float angleDeg = AngleUtils.CreateAngleDegrees(0f, 0f, direction.X, direction.Y);
            SetFacingAngleZ(MathHelper.ToRadians(angleDeg), immediate);
        }

        protected bool _movementIntent;
        protected bool _isJoystickControlled;
        public bool MovementIntent => _movementIntent;

        // protected override void Dispose(bool disposing)
        // {
        //     if (disposing)
        //     {
        //         _animationController?.Dispose();
        //     }
        //     base.Dispose(disposing);
        // }

        protected override void OnWorldChanged(WorldControl newWorld, WorldControl prevWorld)
        {
            base.OnWorldChanged(newWorld, prevWorld);
            UpdateCameraPosition(Position);
            UpdatePosition(new GameTime());
        }
    }
}
