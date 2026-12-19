using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AquariumSaver;

/// <summary>
/// Renders a sprite-based aquarium.
///
/// Preview windows use the three-argument constructor.
///
/// Full-screen monitor windows use the four-argument constructor and pass the
/// monitor's bounds in Windows virtual-desktop coordinates. All full-screen
/// instances then display different viewports into one shared aquarium.
/// </summary>
public sealed class Scene : IDisposable
{
    private static readonly object SharedWorldLock = new();
    private static SharedAquarium? _sharedWorld;

    private readonly SharedAquarium _world;
    private readonly bool _localScene;

    private Rectangle _virtualBounds;
    private Rectangle _viewportBounds;

    // Per-scene static background cache (water gradient + reefs) backed by a Win32 DIB section.
    private DibSurface? _staticBackground;
    private Size _staticBackgroundSize;
    private readonly Matrix _scratchMatrix = new();

    private bool _disposed;

    public Scene(int seed, SettingsData settings, Size size)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _localScene = true;
        _virtualBounds = new Rectangle(Point.Empty, EnsureValidSize(size));
        _viewportBounds = _virtualBounds;
        _world = new SharedAquarium(seed, settings);
    }

    public Scene(int seed, SettingsData settings, Size size, Rectangle viewportBounds)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _localScene = false;
        _virtualBounds = SystemInformation.VirtualScreen;
        _viewportBounds = viewportBounds;

        if (_virtualBounds.Width <= 0 || _virtualBounds.Height <= 0)
            _virtualBounds = new Rectangle(Point.Empty, EnsureValidSize(size));
        if (_viewportBounds.Width <= 0 || _viewportBounds.Height <= 0)
            _viewportBounds = new Rectangle(_virtualBounds.Location, EnsureValidSize(size));

        lock (SharedWorldLock)
        {
            _sharedWorld ??= new SharedAquarium(seed, settings);
            _world = _sharedWorld;
        }
    }

    public Scene(int seed, SettingsData settings, Rectangle virtualBounds, Rectangle viewportBounds)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _localScene = false;
        _virtualBounds = virtualBounds;
        _viewportBounds = viewportBounds;

        if (virtualBounds.Width <= 0 || virtualBounds.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(virtualBounds), "Virtual bounds must have a positive size.");
        if (viewportBounds.Width <= 0 || viewportBounds.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewportBounds), "Viewport bounds must have a positive size.");

        lock (SharedWorldLock)
        {
            _sharedWorld ??= new SharedAquarium(seed, settings);
            _world = _sharedWorld;
        }
    }

    public void SetViewport(Rectangle virtualBounds, Rectangle viewportBounds)
    {
        if (virtualBounds.Width <= 0 || virtualBounds.Height <= 0) return;
        if (viewportBounds.Width <= 0 || viewportBounds.Height <= 0) return;
        _virtualBounds = virtualBounds;
        _viewportBounds = viewportBounds;
    }

    public void Update(double deltaTime) => _world.Advance((float)deltaTime);

    public void Draw(Graphics graphics, Size clientSize)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(graphics);
        if (clientSize.Width <= 0 || clientSize.Height <= 0) return;

        Rectangle virtualBounds, viewportBounds;
        if (_localScene)
        {
            virtualBounds = new Rectangle(0, 0, clientSize.Width, clientSize.Height);
            viewportBounds = virtualBounds;
        }
        else
        {
            virtualBounds = _virtualBounds;
            viewportBounds = _viewportBounds;
        }

        graphics.ResetTransform();
        graphics.ResetClip();

        graphics.CompositingQuality = CompositingQuality.HighSpeed;
        graphics.InterpolationMode = InterpolationMode.Bilinear;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.SmoothingMode = SmoothingMode.None;

        EnsureStaticBackground(clientSize);

        /*
         * The cached bitmap is guaranteed opaque and covers the full client
         * area, so SourceCopy overwrites every pixel without a separate Clear.
         */
        graphics.CompositingMode = CompositingMode.SourceCopy;
        graphics.DrawImageUnscaled(_staticBackground!.Bitmap, 0, 0);

        graphics.CompositingMode = CompositingMode.SourceOver;

        // Pre-compute values used by both fish and bubble drawing
        float viewportHeight = clientSize.Height;
        float viewportScale = Math.Clamp(viewportHeight / 1080f, 0.5f, 3.0f);
        float time = _world.GetCurrentTime();

        if (_localScene)
        {
            Rectangle localBounds = new(0, 0, clientSize.Width, clientSize.Height);
            _world.DrawReefCreatures(graphics, virtualBounds, viewportBounds, localBounds, viewportScale, time);
            _world.DrawFish(graphics, virtualBounds, viewportBounds, _scratchMatrix, offsetX: 0f, offsetY: 0f, alpha: 1.0f);
            _world.DrawClownfishPair(graphics, virtualBounds, viewportBounds, localBounds, 0f, 0f, _scratchMatrix, time);
            _world.DrawBubbles(graphics, localBounds, viewportScale, time);
        }
        else
        {
            // Multi-monitor path: apply viewport translation directly without Graphics.Save/Restore allocations
            float offsetX = -viewportBounds.Left;
            float offsetY = -viewportBounds.Top;
            Rectangle localBounds = new(0, 0, clientSize.Width, clientSize.Height);

            _world.DrawReefCreatures(graphics, virtualBounds, viewportBounds, localBounds, viewportScale, time);
            _world.DrawFish(graphics, virtualBounds, viewportBounds, _scratchMatrix,
                offsetX: offsetX, offsetY: offsetY, alpha: 1.0f);
            graphics.ResetTransform();

            _world.DrawClownfishPair(graphics, virtualBounds, viewportBounds, localBounds, offsetX, offsetY, _scratchMatrix, time);

            // Bubbles use client-local coords (0,0) to (clientSize) — per-screen, like reefs
            _world.DrawBubbles(graphics, localBounds, viewportScale, time);
        }
    }

    /// <summary>
    /// High-performance incremental frame renderer for full-screen / 4K / high-refresh displays.
    /// Restores only the previous frame's dirty rectangles from the cached static background DIB
    /// via native Win32 BitBlt, renders moving fish and bubbles into backSurface, and populates
    /// currDirty with the new sprite bounding rectangles.
    /// </summary>
    internal void DrawIncremental(
        DibSurface backSurface,
        Size clientSize,
        List<Rectangle> prevDirty,
        List<Rectangle> currDirty,
        ref bool forceFullRedraw)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (clientSize.Width <= 0 || clientSize.Height <= 0) return;

        bool bgRebuilt = EnsureStaticBackground(clientSize);
        if (bgRebuilt)
            forceFullRedraw = true;

        currDirty.Clear();

        if (forceFullRedraw)
        {
            backSurface.BlitFrom(_staticBackground!, 0, 0, clientSize.Width, clientSize.Height);
        }
        else
        {
            for (int i = 0; i < prevDirty.Count; i++)
            {
                Rectangle r = prevDirty[i];
                backSurface.BlitFrom(_staticBackground!, r.X, r.Y, r.Width, r.Height);
            }
        }

        Rectangle virtualBounds, viewportBounds;
        float offsetX, offsetY;
        if (_localScene)
        {
            virtualBounds = new Rectangle(0, 0, clientSize.Width, clientSize.Height);
            viewportBounds = virtualBounds;
            offsetX = 0f;
            offsetY = 0f;
        }
        else
        {
            virtualBounds = _virtualBounds;
            viewportBounds = _viewportBounds;
            offsetX = -viewportBounds.Left;
            offsetY = -viewportBounds.Top;
        }

        Graphics graphics = backSurface.Graphics;
        graphics.ResetTransform();
        graphics.ResetClip();
        graphics.CompositingMode = CompositingMode.SourceOver;
        graphics.CompositingQuality = CompositingQuality.HighSpeed;
        graphics.InterpolationMode = InterpolationMode.Bilinear;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.SmoothingMode = SmoothingMode.None;

        float viewportScale = Math.Clamp(clientSize.Height / 1080f, 0.5f, 3.0f);
        float time = _world.GetCurrentTime();
        Rectangle localBounds = new(0, 0, clientSize.Width, clientSize.Height);

        _world.DrawReefCreatures(graphics, virtualBounds, viewportBounds, localBounds,
            viewportScale, time, dirtyRects: currDirty);
        graphics.ResetTransform();

        _world.DrawFish(graphics, virtualBounds, viewportBounds, _scratchMatrix,
            offsetX: offsetX, offsetY: offsetY, alpha: 1.0f,
            dirtyRects: currDirty, clientBounds: localBounds);
        graphics.ResetTransform();

        _world.DrawClownfishPair(graphics, virtualBounds, viewportBounds, localBounds,
            offsetX, offsetY, _scratchMatrix, time, dirtyRects: currDirty);
        graphics.ResetTransform();

        _world.DrawBubbles(graphics, localBounds, viewportScale, time, dirtyRects: currDirty);
    }

    private bool EnsureStaticBackground(Size clientSize)
    {
        Size validSize = EnsureValidSize(clientSize);

        if (_staticBackground != null &&
            _staticBackgroundSize == validSize)
        {
            return false;
        }

        DibSurface newBackground = new(validSize.Width, validSize.Height);
        Graphics g = newBackground.Graphics;

        g.CompositingMode = CompositingMode.SourceCopy;
        g.Clear(Color.Black);

        g.CompositingMode = CompositingMode.SourceOver;
        g.CompositingQuality = CompositingQuality.HighSpeed;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Rectangle localBounds = new(0, 0, validSize.Width, validSize.Height);

        SharedAquarium.DrawWaterBackground(g, localBounds);
        SharedAquarium.DrawReefBackground(g, SpriteAtlas.Instance, localBounds);

        DibSurface? oldBackground = _staticBackground;

        _staticBackground = newBackground;
        _staticBackgroundSize = validSize;

        oldBackground?.Dispose();
        return true;
    }

    private static Size EnsureValidSize(Size size) => new(Math.Max(1, size.Width), Math.Max(1, size.Height));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _staticBackground?.Dispose();
        _staticBackground = null;
        _scratchMatrix.Dispose();
    }
}

internal sealed class SharedAquarium
{
    private readonly object _advanceLock = new();
    private float _prevSimTime;
    private float _currSimTime;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private readonly SpriteAtlas _atlas;
    private readonly FishActor[] _fish;
    private readonly BubbleEmitter[] _bubbleEmitters;
    private readonly float _swimAngleRad;
    private readonly int _clownfishSeed;

    public SharedAquarium(int seed, SettingsData settings)
    {
        SpriteAtlas atlas = SpriteAtlas.Instance;
        _atlas = atlas;
        _clownfishSeed = seed;
        var random = new Random(seed);
        _swimAngleRad = MathF.PI / 180f * Math.Clamp(settings.SwimAngle, SettingsData.SwimAngleMin, SettingsData.SwimAngleMax);

        int speciesCount = atlas.SpeciesCount;
        _fish = new FishActor[speciesCount];

        for (int i = 0; i < speciesCount; i++)
        {
            FishSpriteSet species = atlas.GetSpecies(i);
            SpeciesConfig cfg = settings.GetSpeciesConfig(species.Name);

            // Per-species speed from settings, with individual variation
            float speedVariation = 1.15f + random.NextSingle() * 0.50f;
            float effectiveSpeed = cfg.Speed * speedVariation;
            float swimDuration = 1.0f / effectiveSpeed;
            float restMultiplier = 0.8f + random.NextSingle() * 0.8f;
            float restDuration = swimDuration * restMultiplier;
            float cyclePeriod = swimDuration + restDuration;
            float baseOffset = (i / (float)speciesCount) * cyclePeriod;
            float entryOffset = baseOffset + (random.NextSingle() - 0.5f) * restDuration * 0.5f;

            // Per-species scale from settings, with individual variation
            float scaleVariation = 0.98f + random.NextSingle() * 0.22f;
            float depth = 0.42f + random.NextSingle() * 0.58f;
            int pathSeed = seed * 7919 + i * 104729 + random.Next(int.MaxValue);

            // Pre-compute per-species constants — avoids per-frame lookups and divisions
            Bitmap sampleFrame = species.Frames[0];
            float aspectRatio = sampleFrame.Height / (float)Math.Max(1, sampleFrame.Width);
            float targetWidthAt1080p = species.IsStingray ? 360f : 255f;
            float tailBeatsPerSecond = species.IsStingray
                ? 0.75f + effectiveSpeed * 8f
                : 1.20f + effectiveSpeed * 14f;
            float margin = species.IsStingray ? 0.19f : 0.14f;
            float bobFrequency = species.IsStingray ? 0.16f : 0.24f;
            float bobAmount = species.IsStingray ? 0.008f : 0.011f;

            _fish[i] = new FishActor(species, entryOffset, cyclePeriod, swimDuration, effectiveSpeed,
                cfg.Scale * scaleVariation, depth, random.NextSingle() * MathF.Tau, pathSeed,
                aspectRatio, targetWidthAt1080p, tailBeatsPerSecond,
                margin, bobFrequency, bobAmount, species.FacesRight);
        }

        // Sort fish by depth once after construction — avoids per-frame LINQ allocation.
        Array.Sort(_fish, static (left, right) => left.Depth.CompareTo(right.Depth));

        // Build bubble emitters from settings
        BubbleEmitterConfig[] emitterConfigs = settings.BubbleEmitters.Length > 0
            ? settings.BubbleEmitters
            : [new BubbleEmitterConfig()]; // safety fallback: 1 default

        _bubbleEmitters = new BubbleEmitter[emitterConfigs.Length];
        for (int i = 0; i < emitterConfigs.Length; i++)
        {
            var cfg = emitterConfigs[i];
            _bubbleEmitters[i] = new BubbleEmitter(cfg, random);
        }
    }

    public void Advance(float elapsedSeconds)
    {
        lock (_advanceLock)
        {
            float absoluteTime = (float)_clock.Elapsed.TotalSeconds;
            _prevSimTime = _currSimTime;
            _currSimTime = absoluteTime;
        }
    }

    public float GetCurrentTime() => _currSimTime;

    /// <summary>Draw fish only — applies viewport offset and frustum culling without GraphicsState allocations.</summary>
    public void DrawFish(Graphics graphics, Rectangle virtualBounds, Rectangle viewportBounds,
        Matrix scratchMatrix, float offsetX, float offsetY, float alpha,
        List<Rectangle>? dirtyRects = null, Rectangle clientBounds = default)
    {
        float prevSimTime, currSimTime;
        lock (_advanceLock)
        {
            prevSimTime = _prevSimTime;
            currSimTime = _currSimTime;
        }

        float time = prevSimTime + (currSimTime - prevSimTime) * alpha;
        float viewportHeight = viewportBounds.Height;
        float viewportScale = Math.Clamp(viewportHeight / 1080f, 0.5f, 3.0f);

        DrawFishLayer(graphics, virtualBounds, viewportBounds, scratchMatrix, offsetX, offsetY, viewportScale, time,
            dirtyRects, clientBounds);
    }

    // ── Public static background drawing methods ──

    internal static void DrawWaterBackground(Graphics graphics, Rectangle world)
    {
        using var water = new LinearGradientBrush(world,
            Color.FromArgb(255, 0, 6, 12), Color.FromArgb(255, 0, 0, 2), LinearGradientMode.Vertical);
        graphics.FillRectangle(water, world);

        using var glowPath = new GraphicsPath();
        glowPath.AddEllipse(world.Left + world.Width * 0.12f, world.Top - world.Height * 0.66f,
            world.Width * 0.76f, world.Height * 1.24f);

        using var glow = new PathGradientBrush(glowPath)
        {
            CenterColor = Color.FromArgb(17, 8, 34, 49),
            SurroundColors = [Color.FromArgb(0, 0, 0, 0)]
        };
        graphics.FillPath(glow, glowPath);
    }

    internal static void DrawReefBackground(Graphics graphics, SpriteAtlas atlas, Rectangle worldBounds)
    {
        RectangleF bounds = new(worldBounds.Left, worldBounds.Top, worldBounds.Width, worldBounds.Height);
        DrawCornerReefs(graphics, atlas, bounds);
    }

    private static void DrawCornerReefs(Graphics graphics, SpriteAtlas atlas, RectangleF worldBounds)
    {
        float leftScale = MathF.Min(1.35f, worldBounds.Height * 0.47f / atlas.ReefLeft.Height);
        float rightScale = MathF.Min(1.35f, worldBounds.Height * 0.45f / atlas.ReefRight.Height);

        float leftWidth = atlas.ReefLeft.Width * leftScale;
        float leftHeight = atlas.ReefLeft.Height * leftScale;
        float rightWidth = atlas.ReefRight.Width * rightScale;
        float rightHeight = atlas.ReefRight.Height * rightScale;

        RectangleF leftDestination = new(worldBounds.Left, worldBounds.Bottom - leftHeight, leftWidth, leftHeight);
        RectangleF rightDestination = new(worldBounds.Right - rightWidth, worldBounds.Bottom - rightHeight, rightWidth, rightHeight);

        if (rightDestination.Right > worldBounds.Right + 1f)
            rightDestination.X = worldBounds.Right - rightWidth;

        graphics.DrawImage(atlas.ReefLeft, leftDestination);
        graphics.DrawImage(atlas.ReefRight, rightDestination);
    }

    private void DrawFishLayer(Graphics graphics, Rectangle world, Rectangle viewportBounds,
        Matrix scratchMatrix, float offsetX, float offsetY, float viewportScale, float time,
        List<Rectangle>? dirtyRects = null, Rectangle clientBounds = default)
    {
        float vpLeft = viewportBounds.Left;
        float vpRight = viewportBounds.Right;
        float vpTop = viewportBounds.Top;
        float vpBottom = viewportBounds.Bottom;
        bool transformDirty = false;

        // Fish array is pre-sorted by depth ascending — single pass draws back-to-front.
        for (int i = 0; i < _fish.Length; i++)
        {
            ref readonly FishActor fish = ref _fish[i];

            float cycleTime = PositiveModulo(time - fish.EntryOffset, fish.CyclePeriod);
            if (cycleTime >= fish.SwimDuration) continue;

            int swimIndex = (int)MathF.Floor((time - fish.EntryOffset) / fish.CyclePeriod);
            if (swimIndex < 0) swimIndex = 0;

            int rngSeed = fish.PathSeed + swimIndex * 92821;
            float r0 = HashFloat(rngSeed);
            float r1 = HashFloat(rngSeed + 1);
            float r2 = HashFloat(rngSeed + 2);

            bool movesRight = r0 < 0.5f;
            float baseY = 0.10f + r1 * 0.55f;
            float yDrift = (r2 - 0.5f) * 0.95f;

            float swimProgress = cycleTime / fish.SwimDuration;

            float normalizedX = movesRight
                ? -fish.Margin + swimProgress * (1f + fish.Margin * 2f)
                : 1f + fish.Margin - swimProgress * (1f + fish.Margin * 2f);

            if (normalizedX < -fish.Margin - 0.01f || normalizedX > 1f + fish.Margin + 0.01f) continue;

            float bob = MathF.Sin(time * fish.BobFrequency + fish.Phase) * fish.BobAmount
                      + MathF.Sin(time * 0.11f + fish.Phase * 1.7f) * 0.005f;
            float yAngle = yDrift * swimProgress;

            float x = world.Left + normalizedX * world.Width;
            float y = world.Top + (baseY + bob + yAngle) * world.Height;

            // Size formula anchored to 1080p — uses precomputed TargetWidthAt1080p and AspectRatio
            float depthScale = 0.84f + fish.Depth * 0.30f;
            float width = fish.TargetWidthAt1080p * viewportScale * fish.Scale * depthScale;
            float height = width * fish.AspectRatio;

            // Frustum cull against this monitor's viewport (conservative rotated radius)
            float halfExtent = (width + height) * 0.5f;
            if (x + halfExtent < vpLeft || x - halfExtent > vpRight ||
                y + halfExtent < vpTop || y - halfExtent > vpBottom)
            {
                continue;
            }

            // Frame selection — uses cached Species reference and pre-flipped frames
            int frameCount = fish.Species.FrameCount;
            float framePosition = time * fish.TailBeatsPerSecond * frameCount
                                + fish.Phase / MathF.Tau * frameCount;
            int frame0 = (int)MathF.Floor(framePosition) % frameCount;
            if (frame0 < 0) frame0 += frameCount;

            bool flipHorizontally = fish.FacesRight != movesRight;
            Bitmap sprite0 = flipHorizontally
                ? fish.Species.FramesFlipped[frame0]
                : fish.Species.Frames[frame0];

            // Compute exact instantaneous trajectory velocity (px/s) including diagonal drift and lazy wave
            float vxMag = ((1f + fish.Margin * 2f) / fish.SwimDuration) * world.Width;
            float dbobDt = MathF.Cos(time * fish.BobFrequency + fish.Phase) * fish.BobFrequency * fish.BobAmount
                         + MathF.Cos(time * 0.11f + fish.Phase * 1.7f) * 0.11f * 0.005f;
            float vy = ((yDrift / fish.SwimDuration) + dbobDt) * world.Height;

            float pitchDeg = MathF.Atan2(vy, MathF.Max(1f, vxMag)) * (180f / MathF.PI);
            float maxPitchDeg = MathF.Max(15f, _swimAngleRad * (180f / MathF.PI));
            pitchDeg = Math.Clamp(pitchDeg, -maxPitchDeg, maxPitchDeg);

            // GDI+ positive Rotate() is clockwise: +pitch pitches a right-facing nose down,
            // while -pitch pitches a left-facing nose down.
            float swimAngleDeg = movesRight ? pitchDeg : -pitchDeg;

            float drawX = x + offsetX;
            float drawY = y + offsetY;

            if (MathF.Abs(swimAngleDeg) < 0.05f)
            {
                if (transformDirty)
                {
                    graphics.ResetTransform();
                    transformDirty = false;
                }
                graphics.DrawImage(sprite0, drawX - width * 0.5f, drawY - height * 0.5f, width, height);

                if (dirtyRects != null)
                {
                    AddClampedRect(dirtyRects, clientBounds,
                        drawX - width * 0.5f - 2f, drawY - height * 0.5f - 2f,
                        width + 4f, height + 4f);
                }
            }
            else
            {
                scratchMatrix.Reset();
                scratchMatrix.Translate(drawX, drawY);
                scratchMatrix.Rotate(swimAngleDeg);
                graphics.Transform = scratchMatrix;
                transformDirty = true;
                graphics.DrawImage(sprite0, -width * 0.5f, -height * 0.5f, width, height);

                if (dirtyRects != null)
                {
                    float rad = MathF.Abs(swimAngleDeg) * (MathF.PI / 180f);
                    float cos = MathF.Cos(rad);
                    float sin = MathF.Sin(rad);
                    float halfW = (width * cos + height * sin) * 0.5f + 3f;
                    float halfH = (width * sin + height * cos) * 0.5f + 3f;
                    AddClampedRect(dirtyRects, clientBounds,
                        drawX - halfW, drawY - halfH, halfW * 2f, halfH * 2f);
                }
            }
        }

        if (transformDirty)
        {
            graphics.ResetTransform();
        }
    }

    private static void AddClampedRect(List<Rectangle> list, Rectangle bounds, float x, float y, float w, float h)
    {
        int x0 = Math.Max(bounds.Left, (int)MathF.Floor(x));
        int y0 = Math.Max(bounds.Top, (int)MathF.Floor(y));
        int x1 = Math.Min(bounds.Right, (int)MathF.Ceiling(x + w));
        int y1 = Math.Min(bounds.Bottom, (int)MathF.Ceiling(y + h));
        if (x1 > x0 && y1 > y0)
            list.Add(new Rectangle(x0, y0, x1 - x0, y1 - y0));
    }

    private static float HashFloat(int seed)
    {
        uint x = (uint)seed;
        x = (x ^ 61) ^ (x >> 16);
        x = x * 9;
        x = x ^ (x >> 4);
        x = x * 0x27d4eb2d;
        x = x ^ (x >> 15);
        return (x & 0x7FFFFFFFu) / (float)0x7FFFFFFFu;
    }

    /// <summary>
    /// Draws the unique red fire shrimp on the rightmost monitor's reef, along with the
    /// foreground orange coral and slowly swaying right-reef kelp so the shrimp can crawl
    /// behind both while passing fish (drawn next) always swim in front.
    /// </summary>
    public void DrawReefCreatures(
        Graphics graphics,
        Rectangle virtualBounds,
        Rectangle viewportBounds,
        Rectangle localBounds,
        float viewportScale,
        float time,
        List<Rectangle>? dirtyRects = null)
    {
        if (localBounds.Width <= 0 || localBounds.Height <= 0) return;

        float rightScale = MathF.Min(1.35f, localBounds.Height * 0.45f / _atlas.ReefRight.Height);
        float rightWidth = _atlas.ReefRight.Width * rightScale;
        float rightHeight = _atlas.ReefRight.Height * rightScale;
        float reefX = localBounds.Right - rightWidth;
        float reefY = localBounds.Bottom - rightHeight;

        bool isRightmost = viewportBounds.Right >= virtualBounds.Right - 2;
        if (isRightmost)
        {
            InterpolationMode prevInterp = graphics.InterpolationMode;
            PixelOffsetMode prevPixel = graphics.PixelOffsetMode;
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.None;

            DrawRedShrimp(graphics, localBounds, rightWidth, rightHeight, viewportScale, time, dirtyRects);

            graphics.InterpolationMode = prevInterp;
            graphics.PixelOffsetMode = prevPixel;

            // Draw foreground orange coral over the shrimp so he can crawl behind it,
            // while keeping all passing fish (drawn next) cleanly in front of both.
            if (_atlas.ReefRightForeground != null)
            {
                graphics.DrawImage(_atlas.ReefRightForeground, reefX, reefY, rightWidth, rightHeight);
            }
        }

        // Slowly swaying emerald kelp flora on the right reef (in front of shrimp, behind passing fish)
        Bitmap[] kelpFrames = _atlas.KelpRightFrames;
        if (kelpFrames.Length > 0)
        {
            int frameIdx = (int)MathF.Floor(time * 0.15f * kelpFrames.Length) % kelpFrames.Length;
            if (frameIdx < 0) frameIdx += kelpFrames.Length;
            Bitmap kelpBmp = kelpFrames[frameIdx];

            float kx = reefX + (137f / 640f) * rightWidth;
            float ky = reefY + (414f / 580f) * rightHeight;
            float kw = (189f / 640f) * rightWidth;
            float kh = (166f / 580f) * rightHeight;

            graphics.DrawImage(kelpBmp, kx, ky, kw, kh);
            if (dirtyRects != null)
                AddClampedRect(dirtyRects, localBounds, kx - 2f, ky - 2f, kw + 4f, kh + 4f);
        }
    }

    /// <summary>
    /// Draws the unique swaying sea anemone (leftmost monitor) and the bonded clownfish pair
    /// swimming across the entire multi-monitor span between the leftmost and rightmost reefs.
    /// </summary>
    public void DrawClownfishPair(
        Graphics graphics,
        Rectangle virtualBounds,
        Rectangle viewportBounds,
        Rectangle localBounds,
        float offsetX,
        float offsetY,
        Matrix scratchMatrix,
        float time,
        List<Rectangle>? dirtyRects = null)
    {
        if (localBounds.Width <= 0 || localBounds.Height <= 0) return;

        bool isLeftmost = viewportBounds.Left <= virtualBounds.Left + 2;
        if (isLeftmost)
        {
            float leftScale = MathF.Min(1.35f, localBounds.Height * 0.47f / _atlas.ReefLeft.Height);
            float leftWidth = _atlas.ReefLeft.Width * leftScale;
            float leftHeight = _atlas.ReefLeft.Height * leftScale;

            float anemH = leftHeight * 0.56f;
            float anemCenterX = localBounds.Left + leftWidth * 0.42f;
            float anemBaseY = localBounds.Bottom + anemH * 0.14f;

            Bitmap[] anemFrames = _atlas.AnemoneFrames;
            if (anemFrames.Length > 0)
            {
                int frameIdx = (int)MathF.Floor(time * 0.18f * anemFrames.Length) % anemFrames.Length;
                if (frameIdx < 0) frameIdx += anemFrames.Length;
                Bitmap anemBmp = anemFrames[frameIdx];
                float anemW = anemH * (anemBmp.Width / (float)Math.Max(1, anemBmp.Height));
                float drawX = anemCenterX - anemW * 0.5f;
                float drawY = anemBaseY - anemH;

                graphics.DrawImage(anemBmp, drawX, drawY, anemW, anemH);
                if (dirtyRects != null)
                    AddClampedRect(dirtyRects, localBounds, drawX - 2f, drawY - 2f, anemW + 4f, anemH + 4f);
            }
        }

        float refHeight = virtualBounds.Height > 0 ? virtualBounds.Height : localBounds.Height;
        float worldScale = Math.Clamp(refHeight / 1080f, 0.5f, 3.0f);

        float worldLeftScale = MathF.Min(1.35f, refHeight * 0.47f / _atlas.ReefLeft.Height);
        float worldLeftWidth = _atlas.ReefLeft.Width * worldLeftScale;
        float worldLeftHeight = _atlas.ReefLeft.Height * worldLeftScale;

        float worldRightScale = MathF.Min(1.35f, refHeight * 0.45f / _atlas.ReefRight.Height);
        float worldRightWidth = _atlas.ReefRight.Width * worldRightScale;
        float worldRightHeight = _atlas.ReefRight.Height * worldRightScale;

        float worldAnemH = worldLeftHeight * 0.56f;
        float worldAnemW = worldAnemH * 1.08f;
        float homeX = virtualBounds.Left + worldLeftWidth * 0.42f + worldAnemW * 0.05f;
        float homeY = virtualBounds.Bottom + worldAnemH * 0.14f - worldAnemH * 0.72f;
        float destX = virtualBounds.Right - worldRightWidth * 0.56f;
        float destY = virtualBounds.Bottom - worldRightHeight * 0.55f;
        float arcLift = refHeight * 0.14f;

        InterpolationMode prevInterp = graphics.InterpolationMode;
        PixelOffsetMode prevPixel = graphics.PixelOffsetMode;
        graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        graphics.PixelOffsetMode = PixelOffsetMode.None;

        if (_atlas.Clownfish1 != null)
        {
            DrawBondedClownfish(graphics, scratchMatrix, _atlas.Clownfish1,
                localBounds, offsetX, offsetY, homeX, homeY, destX, destY, worldAnemW, worldAnemH, arcLift,
                widthPx: 66f * worldScale, time: time, scheduleSeed: _clownfishSeed, pairLagSec: 0f,
                personalPhase: 0f, offsetYPersonal: -8f * worldScale, dirtyRects: dirtyRects);
        }

        if (_atlas.Clownfish2 != null)
        {
            DrawBondedClownfish(graphics, scratchMatrix, _atlas.Clownfish2,
                localBounds, offsetX, offsetY, homeX, homeY, destX, destY, worldAnemW, worldAnemH, arcLift,
                widthPx: 60f * worldScale, time: time, scheduleSeed: _clownfishSeed, pairLagSec: 0.95f,
                personalPhase: 2.3f, offsetYPersonal: 9f * worldScale, dirtyRects: dirtyRects);
        }

        graphics.InterpolationMode = prevInterp;
        graphics.PixelOffsetMode = prevPixel;
    }

    private void DrawRedShrimp(
        Graphics graphics,
        Rectangle localBounds,
        float rightWidth,
        float rightHeight,
        float viewportScale,
        float time,
        List<Rectangle>? dirtyRects)
    {
        FishSpriteSet? idleSet = _atlas.ShrimpIdle;
        FishSpriteSet? walkSet = _atlas.ShrimpWalk;
        if (idleSet == null && walkSet == null) return;

        int shrimpSeed = _clownfishSeed + 777;

        // Waypoint positions strictly inside the measured opaque coral silhouette of reef-right.png
        static (float x, float y) ReefPerch(int idx, int seed, Rectangle bounds, float rw, float rh)
        {
            float slopeH = 0.08f + HashUnit(idx * 5 + 17, seed) * 0.64f; // 8% to 72% of reef height
            // Left coral edge steps inward with height (elkhorn at bottom, reef wall at mid-height)
            float minU = slopeH < 0.16f
                ? 0.22f
                : Math.Clamp(0.28f + slopeH * 0.34f, 0.34f, 0.56f);
            float u = minU + HashUnit(idx * 5 + 11, seed) * (0.90f - minU);
            float px = bounds.Right - rw * (1f - u);
            float py = bounds.Bottom - rh * slopeH;
            return (px, py);
        }

        // Deterministic stop-and-scuttle crustacean schedule with constant slow walking speed (~24 px/s)
        float walkSpeedPxPerSec = 24f * viewportScale;
        float safeT = MathF.Max(0f, time);
        float segStart = 0f;
        int segIdx = 0;
        float pauseDur = 5f;
        float walkDur = 3f;
        var p0 = ReefPerch(0, shrimpSeed, localBounds, rightWidth, rightHeight);
        var p1 = ReefPerch(1, shrimpSeed, localBounds, rightWidth, rightHeight);

        for (int k = 0; k < 20000; k++)
        {
            p0 = ReefPerch(k, shrimpSeed, localBounds, rightWidth, rightHeight);
            p1 = ReefPerch(k + 1, shrimpSeed, localBounds, rightWidth, rightHeight);
            float dist = MathF.Sqrt((p1.x - p0.x) * (p1.x - p0.x) + (p1.y - p0.y) * (p1.y - p0.y));
            pauseDur = 10f + HashUnit(k * 3, shrimpSeed) * 18f;                         // 10s – 28s perched, waving tendrils
            walkDur = MathF.Max(1.6f, dist / MathF.Max(8f, walkSpeedPxPerSec));         // constant slow pace
            float segLen = pauseDur + walkDur;
            if (safeT < segStart + segLen)
            {
                segIdx = k;
                break;
            }
            segStart += segLen;
        }

        float localT = safeT - segStart;
        bool isWalking = localT >= pauseDur;
        var (p0x, p0y) = p0;
        var (p1x, p1y) = p1;
        var (prevX, _) = ReefPerch(Math.Max(0, segIdx - 1), shrimpSeed, localBounds, rightWidth, rightHeight);

        float x, y;
        bool facingRight;
        if (!isWalking)
        {
            x = p0x;
            y = p0y;
            facingRight = segIdx == 0 ? false : (p0x >= prevX);
        }
        else
        {
            float s = Math.Clamp((localT - pauseDur) / MathF.Max(0.1f, walkDur), 0f, 1f);
            float ease = s * s * (3f - 2f * s);
            x = p0x + (p1x - p0x) * ease;
            y = p0y + (p1y - p0y) * ease;
            facingRight = MathF.Abs(p1x - p0x) > 1f ? (p1x > p0x) : (p0x >= prevX);
        }

        FishSpriteSet activeSet = (isWalking && walkSet != null) ? walkSet : (idleSet ?? walkSet!);
        // Tendrils wave steadily at all times; walking legs step at a relaxed pace matching his slow crawl
        float cyclesPerSec = isWalking ? 1.15f : 0.42f;
        int frameCount = activeSet.FrameCount;
        int frameIdx = (int)MathF.Floor(time * cyclesPerSec * frameCount) % frameCount;
        if (frameIdx < 0) frameIdx += frameCount;

        bool flip = activeSet.FacesRight != facingRight;
        Bitmap bmp = flip ? activeSet.FramesFlipped[frameIdx] : activeSet.Frames[frameIdx];

        float w = 112f * viewportScale;
        float h = w * (bmp.Height / (float)Math.Max(1, bmp.Width));
        float drawX = MathF.Round(x - w * 0.5f);
        float drawY = MathF.Round(y - h * 0.55f);

        graphics.DrawImage(bmp, drawX, drawY, w, h);
        if (dirtyRects != null)
            AddClampedRect(dirtyRects, localBounds, drawX - 2f, drawY - 2f, w + 4f, h + 4f);
    }

    private static float HashUnit(int index, int seed)
    {
        unchecked
        {
            uint h = (uint)(index * 374761393) ^ (uint)(seed * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0x00FFFFFFu) / (float)0x01000000u;
        }
    }

    private static (float x, float y) EvaluateClownfishPairPath(
        float t, int scheduleSeed, float homeX, float homeY, float destX, float destY,
        float anemW, float anemH, float arcLift, float personalPhase, float personalOffsetY)
    {
        // Scale stroll duration with virtual-desktop span so speed feels just as leisurely across dual monitors
        float spanScale = MathF.Max(0.85f, MathF.Abs(destX - homeX) / 1400f);
        float tripOutDur = 24f * spanScale;
        float tripBackDur = 24f * spanScale;

        // Deterministic per-cycle wait time (~1.4 to ~3.9 minutes) and extended right-reef visit (22–38s)
        float safeT = MathF.Max(0f, t);
        float cycleStart = 0f;
        float homeDur = 110f;
        float visitDur = 28f;
        float cycleLen = homeDur + tripOutDur + visitDur + tripBackDur;

        for (int k = 0; k < 10000; k++)
        {
            homeDur = 85f + HashUnit(k * 2, scheduleSeed) * 150f;
            visitDur = 22f + HashUnit(k * 2 + 1, scheduleSeed) * 16f;
            cycleLen = homeDur + tripOutDur + visitDur + tripBackDur;
            if (safeT < cycleStart + cycleLen)
                break;
            cycleStart += cycleLen;
        }

        float phaseT = safeT - cycleStart;
        float homeEnd = homeDur;
        float tripOutEnd = homeEnd + tripOutDur;
        float visitEnd = tripOutEnd + visitDur;

        // Gentle relaxed personal weave around the pair's shared anchor
        float weaveX = MathF.Sin(t * 0.36f + personalPhase) * anemW * 0.18f;
        float weaveY = MathF.Sin(t * 0.68f + personalPhase * 1.3f) * anemH * 0.12f + personalOffsetY;

        if (phaseT < homeEnd)
        {
            // Hang out and weave lazily around the swaying anemone crown (smooth 4s ease at arrival/departure)
            float edge = MathF.Min(1f, MathF.Min(phaseT, homeEnd - phaseT) / 4f);
            float env = edge * edge * (3f - 2f * edge);
            float loopX = MathF.Sin(phaseT * 0.32f + personalPhase * 0.4f) * anemW * 0.42f * env;
            float loopY = MathF.Sin(phaseT * 0.64f + personalPhase * 0.6f) * anemH * 0.18f * env;
            return (homeX + loopX + weaveX * 0.45f, homeY + loopY + weaveY * 0.55f);
        }
        if (phaseT < tripOutEnd)
        {
            // Leisurely stroll together across the tank to the right reef on a gentle upward arc
            float s = (phaseT - homeEnd) / tripOutDur;
            float ease = s * s * (3f - 2f * s);
            float x = homeX + (destX - homeX) * ease;
            float y = homeY + (destY - homeY) * ease - MathF.Sin(s * MathF.PI) * arcLift;
            return (x + weaveX * 0.22f, y + weaveY * 0.5f);
        }
        if (phaseT < visitEnd)
        {
            // Explore and linger together around the right reef corals & red shrimp (smooth 3.5s ease)
            float vLocal = phaseT - tripOutEnd;
            float edge = MathF.Min(1f, MathF.Min(vLocal, visitDur - vLocal) / 3.5f);
            float env = edge * edge * (3f - 2f * edge);
            float loopX = MathF.Sin(vLocal * 0.30f + personalPhase * 0.5f) * anemW * 0.40f * env;
            float loopY = MathF.Cos(vLocal * 0.55f + personalPhase) * anemH * 0.18f * env;
            return (destX + loopX + weaveX * 0.35f, destY + loopY + weaveY * 0.55f);
        }
        else
        {
            // Leisurely stroll home together back to the bottom-left sea anemone
            float s = Math.Clamp((phaseT - visitEnd) / tripBackDur, 0f, 1f);
            float ease = s * s * (3f - 2f * s);
            float x = destX + (homeX - destX) * ease;
            float y = destY + (homeY - destY) * ease - MathF.Sin(s * MathF.PI) * (arcLift * 0.85f);
            return (x + weaveX * 0.22f, y + weaveY * 0.5f);
        }
    }

    private static void DrawBondedClownfish(
        Graphics graphics, Matrix scratchMatrix, FishSpriteSet species,
        Rectangle localBounds, float offsetX, float offsetY,
        float homeX, float homeY, float destX, float destY,
        float anemW, float anemH, float arcLift,
        float widthPx, float time, int scheduleSeed, float pairLagSec, float personalPhase, float offsetYPersonal,
        List<Rectangle>? dirtyRects)
    {
        float t = time - pairLagSec;
        const float dt = 0.08f;
        var (wx, wy) = EvaluateClownfishPairPath(t, scheduleSeed, homeX, homeY, destX, destY, anemW, anemH, arcLift, personalPhase, offsetYPersonal);
        var (xNext, yNext) = EvaluateClownfishPairPath(t + dt, scheduleSeed, homeX, homeY, destX, destY, anemW, anemH, arcLift, personalPhase, offsetYPersonal);
        var (xPrev, yPrev) = EvaluateClownfishPairPath(t - dt, scheduleSeed, homeX, homeY, destX, destY, anemW, anemH, arcLift, personalPhase, offsetYPersonal);

        float x = wx + offsetX;
        float y = wy + offsetY;

        float vx = (xNext - xPrev) / (2f * dt);
        float vy = (yNext - yPrev) / (2f * dt);

        // Determine facing direction cleanly; use slightly wider lookahead when turning so it never flickers
        bool movesRight = MathF.Abs(vx) > 2.5f
            ? vx > 0f
            : (EvaluateClownfishPairPath(t + 0.4f, scheduleSeed, homeX, homeY, destX, destY, anemW, anemH, arcLift, personalPhase, offsetYPersonal).x >= wx);

        float speedMag = MathF.Sqrt(vx * vx + vy * vy);
        float pitchDeg = speedMag > 4f
            ? MathF.Atan2(vy, MathF.Max(14f, MathF.Abs(vx))) * (180f / MathF.PI)
            : 0f;
        pitchDeg = Math.Clamp(pitchDeg, -14f, 14f);
        float swimAngleDeg = movesRight ? pitchDeg : -pitchDeg;

        // Relaxed clownfish waggle that picks up gently on their leisurely stroll
        float beatsPerSec = speedMag > 25f ? 1.55f : 1.15f;
        int frameCount = species.FrameCount;
        int frameIdx = (int)MathF.Floor(time * beatsPerSec * frameCount + personalPhase * 3f) % frameCount;
        if (frameIdx < 0) frameIdx += frameCount;

        bool flip = species.FacesRight != movesRight;
        Bitmap bmp = flip ? species.FramesFlipped[frameIdx] : species.Frames[frameIdx];

        float aspect = bmp.Height / (float)Math.Max(1, bmp.Width);
        float w = widthPx;
        float h = w * aspect;

        // Skip drawing if completely off this monitor's viewport
        float cullMargin = MathF.Max(w, h);
        if (x + cullMargin < localBounds.Left || x - cullMargin > localBounds.Right ||
            y + cullMargin < localBounds.Top || y - cullMargin > localBounds.Bottom)
        {
            return;
        }

        if (MathF.Abs(swimAngleDeg) < 0.1f)
        {
            graphics.ResetTransform();
            graphics.DrawImage(bmp, MathF.Round(x - w * 0.5f), MathF.Round(y - h * 0.5f), w, h);
            if (dirtyRects != null)
                AddClampedRect(dirtyRects, localBounds, x - w * 0.5f - 2f, y - h * 0.5f - 2f, w + 4f, h + 4f);
        }
        else
        {
            scratchMatrix.Reset();
            scratchMatrix.Translate(MathF.Round(x), MathF.Round(y));
            scratchMatrix.Rotate(swimAngleDeg);
            graphics.Transform = scratchMatrix;
            graphics.DrawImage(bmp, -w * 0.5f, -h * 0.5f, w, h);
            graphics.ResetTransform();

            if (dirtyRects != null)
            {
                float rad = MathF.Abs(swimAngleDeg) * (MathF.PI / 180f);
                float cos = MathF.Cos(rad);
                float sin = MathF.Sin(rad);
                float halfW = (w * cos + h * sin) * 0.5f + 3f;
                float halfH = (w * sin + h * cos) * 0.5f + 3f;
                AddClampedRect(dirtyRects, localBounds, x - halfW, y - halfH, halfW * 2f, halfH * 2f);
            }
        }
    }

    public void DrawBubbles(Graphics graphics, Rectangle viewport, float viewportScale, float time,
        List<Rectangle>? dirtyRects = null)
    {
        float referenceHeight = viewport.Height;
        float viewportLeft = viewport.Left;
        float viewportTop = viewport.Top;
        float viewportWidth = viewport.Width;

        // Render bubbles with crisp NearestNeighbor pixel art and Win95 pixel-grid snapping
        // so they match the retro pixelated fish and coral reefs instead of smooth modern blurring.
        InterpolationMode prevInterp = graphics.InterpolationMode;
        PixelOffsetMode prevOffset = graphics.PixelOffsetMode;
        graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        graphics.PixelOffsetMode = PixelOffsetMode.None;

        int pixelStep = Math.Max(1, (int)MathF.Round(viewportScale * 1.5f));
        float bubbleTime = MathF.Floor(time * 24f) / 24f;

        try
        {
            foreach (BubbleEmitter emitter in _bubbleEmitters)
            {
                if (!emitter.Enabled) continue;

                // Advance emission: spawn new bubbles if it's time and cap not reached
                emitter.AdvanceEmission(time);

                // Purge expired bubbles in-place (no allocations)
                emitter.PurgeExpired(time);

                // Draw active bubbles
                for (int i = 0; i < emitter.Count; i++)
                {
                    ref Bubble bubble = ref emitter[i];

                    // Compute float progress from quantized retro bubble time
                    float floatProgress = Math.Clamp((bubbleTime - bubble.SpawnTime) / bubble.Duration, 0f, 1.05f);

                    // Diameter with growth snapped cleanly to even pixelStep multiples to prevent shimmer
                    float diameterAt1080p = bubble.SizeAt1080p * (0.85f + floatProgress * 0.35f);
                    int rawDiam = Math.Max(4, (int)MathF.Round(diameterAt1080p * viewportScale));
                    int diamStep = pixelStep * 2;
                    int snappedDiam = Math.Max(diamStep, ((rawDiam + pixelStep) / diamStep) * diamStep);

                    // Horizontal position with sway — snapped to Win95 pixel grid
                    float sway = MathF.Sin(bubbleTime * 1.75f + bubble.SwayPhase) * referenceHeight * 0.008f;
                    float halfDiam = snappedDiam * 0.5f;
                    float rawX = Math.Clamp(viewportLeft + (emitter.X * 0.01f) * viewportWidth + sway,
                        viewportLeft + halfDiam, viewportLeft + viewportWidth - halfDiam);

                    // Vertical position: linear rise from emitter Y to top of screen, snapped to pixel grid
                    float startY = viewportTop + (emitter.Y * 0.01f) * referenceHeight;
                    float rawY = startY - floatProgress * referenceHeight;

                    int snappedX = (int)MathF.Round(rawX / pixelStep) * pixelStep;
                    int snappedY = (int)MathF.Round(rawY / pixelStep) * pixelStep;

                    DrawBubble(graphics, snappedX, snappedY, snappedDiam);

                    if (dirtyRects != null)
                    {
                        AddClampedRect(dirtyRects, viewport,
                            snappedX - halfDiam - 2f, snappedY - halfDiam - 2f,
                            snappedDiam + 4f, snappedDiam + 4f);
                    }
                }
            }
        }
        finally
        {
            graphics.InterpolationMode = prevInterp;
            graphics.PixelOffsetMode = prevOffset;
        }
    }

    private void DrawBubble(Graphics graphics, int x, int y, int diameter)
    {
        Bitmap sprite = _atlas.GetBubbleForDiameter(diameter);
        int left = x - (diameter >> 1);
        int top = y - (diameter >> 1);
        graphics.DrawImage(sprite, left, top, diameter, diameter);
    }

    private static float PositiveModulo(float value, float modulus)
    {
        float result = value % modulus;
        return result < 0f ? result + modulus : result;
    }

    private readonly struct FishActor
    {
        public FishSpriteSet Species { get; }            // cached reference — avoids per-frame atlas lookup
        public float EntryOffset { get; }
        public float CyclePeriod { get; }
        public float SwimDuration { get; }
        public float Speed { get; }
        public float Scale { get; }
        public float Depth { get; }
        public float Phase { get; }
        public int PathSeed { get; }
        public float AspectRatio { get; }                // precomputed sprite height/width
        public float TargetWidthAt1080p { get; }         // precomputed per-species
        public float TailBeatsPerSecond { get; }         // precomputed per-species
        public float Margin { get; }                     // precomputed per-species (stingray vs fish)
        public float BobFrequency { get; }               // precomputed per-species
        public float BobAmount { get; }                  // precomputed per-species
        public bool FacesRight { get; }                  // cached from species

        public FishActor(FishSpriteSet species, float entryOffset, float cyclePeriod, float swimDuration,
            float speed, float scale, float depth, float phase, int pathSeed,
            float aspectRatio, float targetWidthAt1080p, float tailBeatsPerSecond,
            float margin, float bobFrequency, float bobAmount, bool facesRight)
        {
            Species = species; EntryOffset = entryOffset; CyclePeriod = cyclePeriod;
            SwimDuration = swimDuration; Speed = speed; Scale = scale; Depth = depth;
            Phase = phase; PathSeed = pathSeed;
            AspectRatio = aspectRatio; TargetWidthAt1080p = targetWidthAt1080p;
            TailBeatsPerSecond = tailBeatsPerSecond;
            Margin = margin; BobFrequency = bobFrequency; BobAmount = bobAmount;
            FacesRight = facesRight;
        }
    }

    // ── BubbleEmitter — runtime state for one configurable emitter ────────────

    private sealed class BubbleEmitter
    {
        public const int MaxActiveBubbles = 8;

        public float X { get; }           // 0-100 % from left
        public float Y { get; }           // 0-100 % from top
        public bool Enabled { get; }

        private float _duration;          // seconds for a bubble to float from Y to top
        private float _nextEmissionTime;  // simulated seconds when next bubble spawns
        private readonly float _sizeMin;
        private readonly float _sizeMax;
        private readonly Random _random;

        // Fixed-size array + count — avoids List<T>.RemoveAt() array copies and allocations
        private readonly Bubble[] _bubbles = new Bubble[MaxActiveBubbles];
        private int _count;

        public int Count => _count;

        public ref Bubble this[int index] => ref _bubbles[index];

        public BubbleEmitter(BubbleEmitterConfig cfg, Random random)
        {
            X = cfg.X;
            Y = cfg.Y;
            _sizeMin = cfg.SizeMin;
            _sizeMax = cfg.SizeMax;
            Enabled = cfg.Enabled;
            _random = random;

            // Base ~8 seconds at speed 1.0; scaled inversely
            _duration = 8.0f / cfg.Speed;

            // Stagger first emission so emitters don't sync
            _nextEmissionTime = _random.NextSingle() * 1.0f;
        }

        public void AdvanceEmission(float currentTime)
        {
            if (!Enabled) return;

            if (currentTime >= _nextEmissionTime && _count < MaxActiveBubbles)
            {
                // Spawn a new bubble
                float sizeRange = _sizeMax - _sizeMin;
                _bubbles[_count++] = new Bubble
                {
                    SizeAt1080p = _sizeMin + sizeRange * _random.NextSingle(),
                    SwayPhase = _random.NextSingle() * MathF.Tau,
                    SpawnTime = currentTime,
                    Duration = _duration,
                };

                // Schedule next emission: random interval [0.3, 1.5] seconds
                _nextEmissionTime = currentTime + 0.3f + _random.NextSingle() * 1.2f;
            }
            else if (_count >= MaxActiveBubbles)
            {
                // Cap reached — advance nextEmissionTime so we don't retry every frame
                _nextEmissionTime = currentTime + 0.3f;
            }
        }

        /// <summary>Remove expired bubbles in-place (swap with last to avoid array copy).</summary>
        public void PurgeExpired(float time)
        {
            int write = 0;
            for (int read = 0; read < _count; read++)
            {
                float progress = (time - _bubbles[read].SpawnTime) / _bubbles[read].Duration;
                if (progress <= 1.0f)
                {
                    if (write != read) _bubbles[write] = _bubbles[read];
                    write++;
                }
            }
            _count = write;
        }
    }

    // ── Bubble — individual particle ──────────────────────────────────────────

    private struct Bubble
    {
        public float SizeAt1080p;
        public float SwayPhase;
        public float SpawnTime;    // simulated seconds when this bubble was spawned
        public float Duration;     // total float time in seconds (8.0 / speed)
    }
}

/// <summary>
/// Loads the generated PNG assets and keeps them in memory.
/// </summary>
internal sealed class SpriteAtlas
{
    private static readonly Lazy<SpriteAtlas> LazyInstance =
        new(() => new SpriteAtlas(), isThreadSafe: true);

    private readonly List<FishSpriteSet> _fish = new();
    private Bitmap[] _bubbles = null!;               // sorted by visible diameter, ascending
    private float[] _bubbleDiameters = null!;        // precomputed visible diameters

    public static SpriteAtlas Instance => LazyInstance.Value;
    public string RootDirectory { get; }
    public float FrameRate { get; }
    public int SpeciesCount => _fish.Count;
    public Bitmap ReefLeft { get; }
    public Bitmap ReefRight { get; }
    public Bitmap? ReefRightForeground { get; }
    public Bitmap[] KelpRightFrames { get; }
    public Bitmap[] AnemoneFrames { get; }
    public FishSpriteSet? Clownfish1 { get; }
    public FishSpriteSet? Clownfish2 { get; }
    public FishSpriteSet? ShrimpIdle { get; }
    public FishSpriteSet? ShrimpWalk { get; }

    private SpriteAtlas()
    {
        RootDirectory = LocateSpriteDirectory();
        string manifestPath = Path.Combine(RootDirectory, "manifest.json");
        string json = File.ReadAllText(manifestPath);

        var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        SpriteManifest manifest = JsonSerializer.Deserialize<SpriteManifest>(json, jsonOptions)
            ?? throw new InvalidDataException("Sprites/manifest.json is empty or invalid.");

        FrameRate = manifest.FrameRate > 0f ? manifest.FrameRate : 8f;
        LoadFishParallel(manifest);
        LoadBubbles(manifest);

        SpriteReefManifest reef = manifest.Reef
            ?? throw new InvalidDataException("The sprite manifest does not contain a reef section.");
        ReefLeft = LoadBitmapOptimized(reef.Left);
        ReefRight = LoadBitmapOptimized(reef.Right);
        string rightFgRel = "Reef/reef-right-fg.png";
        string rightFgFull = Path.GetFullPath(Path.Combine(RootDirectory, rightFgRel.Replace('/', Path.DirectorySeparatorChar)));
        ReefRightForeground = File.Exists(rightFgFull) ? LoadBitmapOptimized(rightFgRel) : null;
        KelpRightFrames = LoadOptionalFrameSequence("Reef/kelp-right", 24);
        AnemoneFrames = LoadOptionalFrameSequence("Reef/anemone", 24);
        Clownfish1 = LoadOptionalFishSpecies("clownfish-1", "Fish/clownfish-1", 24, facesRight: true);
        Clownfish2 = LoadOptionalFishSpecies("clownfish-2", "Fish/clownfish-2", 24, facesRight: false);
        ShrimpIdle = LoadOptionalFishSpecies("shrimp-idle", "Reef/shrimp-idle", 24, facesRight: false);
        ShrimpWalk = LoadOptionalFishSpecies("shrimp-walk", "Reef/shrimp-walk", 24, facesRight: false);
    }

    private Bitmap[] LoadOptionalFrameSequence(string relativeDir, int frameCount)
    {
        string normalized = relativeDir.Replace('/', Path.DirectorySeparatorChar);
        string dirPath = Path.GetFullPath(Path.Combine(RootDirectory, normalized));
        if (!Directory.Exists(dirPath)) return Array.Empty<Bitmap>();

        var frames = new List<Bitmap>(frameCount);
        for (int i = 0; i < frameCount; i++)
        {
            string rel = Path.Combine(relativeDir, $"frame-{i:00}.png");
            string full = Path.GetFullPath(Path.Combine(RootDirectory, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!File.Exists(full)) break;
            frames.Add(LoadBitmapOptimized(rel));
        }
        return frames.ToArray();
    }

    private FishSpriteSet? LoadOptionalFishSpecies(string name, string relativeDir, int frameCount, bool facesRight)
    {
        Bitmap[] frames = LoadOptionalFrameSequence(relativeDir, frameCount);
        if (frames.Length == 0) return null;

        var flipped = new Bitmap[frames.Length];
        for (int i = 0; i < frames.Length; i++)
        {
            Bitmap f = (Bitmap)frames[i].Clone();
            f.RotateFlip(RotateFlipType.RotateNoneFlipX);
            flipped[i] = f;
        }
        return new FishSpriteSet(name, facesRight, 1f, 0.02f, false, frames, flipped);
    }

    public FishSpriteSet GetSpecies(int speciesIndex)
    {
        if (_fish.Count == 0) throw new InvalidOperationException("No fish species were loaded.");
        speciesIndex = PositiveModulo(speciesIndex, _fish.Count);
        return _fish[speciesIndex];
    }

    public Bitmap GetFishFrame(int speciesIndex, int frameIndex)
    {
        FishSpriteSet species = GetSpecies(speciesIndex);
        if (species.FrameCount == 0) throw new InvalidOperationException($"Species '{species.Name}' has no frames.");
        frameIndex = PositiveModulo(frameIndex, species.FrameCount);
        return species.Frames[frameIndex];
    }

    /// <summary>Binary-search for the closest bubble sprite by precomputed visible diameter.</summary>
    public Bitmap GetBubbleForDiameter(float diameter)
    {
        int lo = 0, hi = _bubbleDiameters.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (_bubbleDiameters[mid] < diameter) lo = mid + 1;
            else hi = mid;
        }
        // Check lo and lo-1 for the true closest
        if (lo > 0)
        {
            float diffLo = MathF.Abs(_bubbleDiameters[lo] - diameter);
            float diffPrev = MathF.Abs(_bubbleDiameters[lo - 1] - diameter);
            if (diffPrev <= diffLo) lo--;
        }
        return _bubbles[lo];
    }

    /// <summary>Load all fish species in parallel — each species' frames are loaded concurrently.</summary>
    private void LoadFishParallel(SpriteManifest manifest)
    {
        SpriteFishManifest[] entries = manifest.Fish ?? Array.Empty<SpriteFishManifest>();
        if (entries.Length == 0)
            throw new InvalidDataException("No fish entries were found in Sprites/manifest.json.");

        var loadedSpecies = new FishSpriteSet[entries.Length];

        Parallel.For(0, entries.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(entries.Length, Environment.ProcessorCount) }, i =>
        {
            SpriteFishManifest entry = entries[i];
            if (string.IsNullOrWhiteSpace(entry.Name)) return;
            if (string.IsNullOrWhiteSpace(entry.Directory))
                throw new InvalidDataException($"Fish '{entry.Name}' does not specify a directory.");

            int frameCount = Math.Max(1, entry.Frames);
            var frames = new Bitmap[frameCount];
            var framesFlipped = new Bitmap[frameCount];

            // Load frames sequentially per-species and pre-generate horizontally flipped copies
            // so runtime rendering never needs ScaleTransform(-1, 1).
            for (int frame = 0; frame < frameCount; frame++)
            {
                string relativePath = Path.Combine(entry.Directory, $"frame-{frame:00}.png");
                Bitmap bmp = LoadBitmapOptimized(relativePath);
                frames[frame] = bmp;

                Bitmap flipped = (Bitmap)bmp.Clone();
                flipped.RotateFlip(RotateFlipType.RotateNoneFlipX);
                framesFlipped[frame] = flipped;
            }

            float nominalScale = entry.NominalScale > 0f ? Math.Clamp(entry.NominalScale, 0.25f, 10f) : 1f;
            float speed = entry.Speed > 0f ? Math.Clamp(entry.Speed, 0.002f, 0.15f) : 0.02f;
            bool isStingray = string.Equals(entry.Movement, "stingray", StringComparison.OrdinalIgnoreCase);

            loadedSpecies[i] = new FishSpriteSet(entry.Name, entry.FacesRight, nominalScale, speed, isStingray, frames, framesFlipped);
        });

        foreach (var species in loadedSpecies)
        {
            if (species != null) _fish.Add(species);
        }

        if (_fish.Count == 0)
            throw new InvalidDataException("No fish entries were loaded from Sprites/manifest.json.");
    }

    private void LoadBubbles(SpriteManifest manifest)
    {
        string[] paths = manifest.Bubbles ?? Array.Empty<string>();
        var loaded = new List<Bitmap>(paths.Length);

        foreach (string relativePath in paths)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) continue;
            loaded.Add(LoadBitmapOptimized(relativePath));
        }

        if (loaded.Count == 0)
            throw new InvalidDataException("No bubble entries were found in Sprites/manifest.json.");

        loaded.Sort((a, b) => a.Width.CompareTo(b.Width));
        _bubbles = loaded.ToArray();
        _bubbleDiameters = new float[_bubbles.Length];
        for (int i = 0; i < _bubbles.Length; i++)
            _bubbleDiameters[i] = Math.Max(1f, _bubbles[i].Width - 12f);
    }

    /// <summary>
    /// Optimized bitmap loader — uses Image.Clone() with target pixel format instead of
    /// a full Graphics draw pipeline. Clone() performs a near-native pixel-format conversion
    /// that is significantly faster than CreateGraphics + DrawImageUnscaled.
    /// </summary>
    private Bitmap LoadBitmapOptimized(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new InvalidDataException("The sprite manifest contains an empty image path.");

        string normalized = relativePath.Replace('/', Path.DirectorySeparatorChar);
        string fullPath = Path.GetFullPath(Path.Combine(RootDirectory, normalized));

        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Required aquarium sprite was not found: {relativePath}", fullPath);

        // Clone into Format32bppPArgb — this is a native blit, not a GDI+ draw call
        using var source = new Bitmap(fullPath);
        Bitmap result = source.Clone(
            new Rectangle(0, 0, source.Width, source.Height),
            PixelFormat.Format32bppPArgb);

        if (result == null)
            throw new InvalidDataException($"Failed to convert sprite to PArgb format: {relativePath}");

        return result;
    }

    private static string LocateSpriteDirectory()
    {
        string baseDirectory = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDirectory, "Sprites"),
            Path.Combine(Environment.CurrentDirectory, "Sprites"),
            Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "Sprites")),
            Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "..", "Sprites"))
        };

        foreach (string candidate in candidates)
        {
            string manifestPath = Path.Combine(candidate, "manifest.json");
            if (File.Exists(manifestPath)) return Path.GetFullPath(candidate);
        }

        string expectedPath = Path.Combine(baseDirectory, "Sprites", "manifest.json");
        throw new DirectoryNotFoundException(
            "The aquarium sprite directory was not found. " +
            $"Expected the manifest at '{expectedPath}'.");
    }

    private static int PositiveModulo(int value, int modulus)
    {
        int result = value % modulus;
        return result < 0 ? result + modulus : result;
    }

    private sealed class SpriteManifest
    {
        public float FrameRate { get; set; } = 8f;
        public SpriteFishManifest[] Fish { get; set; } = Array.Empty<SpriteFishManifest>();
        public SpriteReefManifest? Reef { get; set; } = new();
        public string[] Bubbles { get; set; } = Array.Empty<string>();
    }

    private sealed class SpriteFishManifest
    {
        public string Name { get; set; } = string.Empty;
        public string Directory { get; set; } = string.Empty;
        public int Frames { get; set; } = 12;
        public bool FacesRight { get; set; }
        public float NominalScale { get; set; } = 1f;
        public float Speed { get; set; } = 0.02f;
        public string Movement { get; set; } = "fish";
    }

    private sealed class SpriteReefManifest
    {
        public string Left { get; set; } = string.Empty;
        public string Right { get; set; } = string.Empty;
    }
}

internal sealed class FishSpriteSet
{
    public string Name { get; }
    public bool FacesRight { get; }
    public float NominalScale { get; }
    public float Speed { get; }
    public bool IsStingray { get; }
    public Bitmap[] Frames { get; }
    public Bitmap[] FramesFlipped { get; }
    public int FrameCount => Frames.Length;

    public FishSpriteSet(string name, bool facesRight, float nominalScale, float speed, bool isStingray, Bitmap[] frames, Bitmap[] framesFlipped)
    {
        Name = name; FacesRight = facesRight; NominalScale = nominalScale;
        Speed = speed; IsStingray = isStingray; Frames = frames; FramesFlipped = framesFlipped;
    }
}
