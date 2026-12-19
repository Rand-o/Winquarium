using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AquariumSpriteGenerator;

internal static class Program
{
    private const int ExpectedSourceWidth = 1339;
    private const int ExpectedSourceHeight = 800;

    /*
     * Continuous (unquantized) poses for smooth swimming animation.
     * 30 FPS animation rate — enough unique poses per cycle.
     */
    private const int PlaybackFrameRate = 30;
    private const int FramePadding = 28;

    private const byte MinimumVisibleAlpha = 16;

    private static readonly CreatureDefinition[] Creatures =
    [
        new(
            Name: "yellow-butterflyfish",
            SourceBounds: new Rectangle(214, 146, 164, 112),
            FacesRight: true,
            NominalScale: 0.85f,
            Speed: 0.024f,
            Style: AnimationStyle.NormalFish,
            FrameCount: 30,
            TailHingeX: 33f,
            TailAmplitude: 7f,
            TailCompression: 0.14f,
            BodyFlex: 1.2f,
            SideFin: Fin(
                pivotX: 113f,
                pivotY: 71f,
                maximumAngle: 15f,
                points: new[]
                {
                    P(114f, 65f),
                    P(106f, 64f),
                    P(97f, 67f),
                    P(95f, 73f),
                    P(99f, 78f),
                    P(108f, 78f),
                    P(114f, 75f)
                })),



        new(
            Name: "stingray",
            SourceBounds: new Rectangle(511, 53, 226, 108),
            FacesRight: false,
            NominalScale: 0.85f,
            Speed: 0.014f,
            Style: AnimationStyle.Stingray,
            FrameCount: 40,
            TailHingeX: 0f,
            TailAmplitude: 0f,
            TailCompression: 0f,
            BodyFlex: 0f,
            SideFin: null),

        new(
            Name: "blue-triggerfish",
            SourceBounds: new Rectangle(538, 190, 238, 172),
            FacesRight: true,
            NominalScale: 1.30f,
            Speed: 0.020f,
            Style: AnimationStyle.Triggerfish,
            FrameCount: 40,
            TailHingeX: 61f,
            TailAmplitude: 8f,
            TailCompression: 0.16f,
            BodyFlex: 1.8f,
            SideFin: Fin(
                pivotX: 144f,
                pivotY: 106f,
                maximumAngle: 16f,
                points: new[]
                {
                    P(145f, 100f),
                    P(138f, 95f),
                    P(130f, 97f),
                    P(128f, 106f),
                    P(131f, 114f),
                    P(139f, 115f),
                    P(145f, 112f)
                })),

        new(
            Name: "blue-tang",
            SourceBounds: new Rectangle(992, 201, 164, 96),
            FacesRight: false,
            NominalScale: 1.10f,
            Speed: 0.029f,
            Style: AnimationStyle.NormalFish,
            FrameCount: 30,
            TailHingeX: 132f,
            TailAmplitude: 7f,
            TailCompression: 0.15f,
            BodyFlex: 1.2f,
            SideFin: Fin(
                pivotX: 37f,
                pivotY: 58f,
                maximumAngle: 16f,
                points: new[]
                {
                    P(35f, 56f),
                    P(41f, 51f),
                    P(47f, 49f),
                    P(50f, 54f),
                    P(48f, 60f),
                    P(42f, 62f),
                    P(36f, 61f)
                })),



        new(
            Name: "moorish-idol",
            SourceBounds: new Rectangle(333, 293, 194, 134),
            FacesRight: true,
            NominalScale: 1.10f,
            Speed: 0.025f,
            Style: AnimationStyle.NormalFish,
            FrameCount: 30,
            TailHingeX: 62f,
            TailAmplitude: 7f,
            TailCompression: 0.15f,
            BodyFlex: 1.4f,
            SideFin: TranslucentFin(
                pivotX: 134f,
                pivotY: 80f,
                maximumAngle: 16f,
                baseColor: new Color32(215, 224, 232, 145),
                rayColor: new Color32(248, 250, 255, 200),
                points: new[]
                {
                    P(135f, 76f),
                    P(127f, 73f),
                    P(117f, 75f),
                    P(114f, 82f),
                    P(119f, 89f),
                    P(128f, 89f),
                    P(135f, 85f)
                })),



        new(
            Name: "orange-butterflyfish",
            SourceBounds: new Rectangle(596, 387, 172, 108),
            FacesRight: true,
            NominalScale: 0.88f,
            Speed: 0.021f,
            Style: AnimationStyle.NormalFish,
            FrameCount: 30,
            TailHingeX: 37f,
            TailAmplitude: 7f,
            TailCompression: 0.15f,
            BodyFlex: 1.3f,
            SideFin: TranslucentFin(
                pivotX: 130f,
                pivotY: 73f,
                maximumAngle: 15f,
                baseColor: new Color32(246, 226, 155, 140),
                rayColor: new Color32(255, 245, 200, 195),
                points: new[]
                {
                    P(131f, 69f),
                    P(123f, 66f),
                    P(113f, 69f),
                    P(111f, 75f),
                    P(116f, 81f),
                    P(125f, 81f),
                    P(131f, 77f)
                })),



        new(
            Name: "clown-triggerfish",
            SourceBounds: new Rectangle(674, 500, 169, 91),
            FacesRight: false,
            NominalScale: 1.30f,
            Speed: 0.023f,
            Style: AnimationStyle.Triggerfish,
            FrameCount: 40,
            TailHingeX: 137f,
            TailAmplitude: 7f,
            TailCompression: 0.16f,
            BodyFlex: 1.5f,
            SideFin: TranslucentFin(
                pivotX: 52f,
                pivotY: 53f,
                maximumAngle: 15f,
                baseColor: new Color32(195, 232, 236, 145),
                rayColor: new Color32(238, 250, 252, 205),
                points: new[]
                {
                    P(51f, 49f),
                    P(58f, 47f),
                    P(65f, 49f),
                    P(67f, 54f),
                    P(64f, 59f),
                    P(57f, 60f),
                    P(51f, 57f)
                }))
    ];

    public static int Main(string[] args)
    {
        string sourcePath = args.Length > 0
            ? args[0]
            : "sprites.png";

        string outputDirectory = args.Length > 1
            ? args[1]
            : "Sprites";

        if (!File.Exists(sourcePath))
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("Source image not found:");
            Console.Error.WriteLine(Path.GetFullPath(sourcePath));
            Console.Error.WriteLine();
            Console.Error.WriteLine(
                "Usage: dotnet run --configuration Release -- " +
                "sprites.png Sprites");

            return 1;
        }

        try
        {
            using var loaded = new Bitmap(sourcePath);
            using Bitmap sourceBitmap = ConvertToArgb(loaded);

            Console.WriteLine();
            Console.WriteLine(
                $"Loaded source: {sourceBitmap.Width}x{sourceBitmap.Height}");

            if (sourceBitmap.Width != ExpectedSourceWidth ||
                sourceBitmap.Height != ExpectedSourceHeight)
            {
                Console.Error.WriteLine();
                Console.Error.WriteLine(
                    $"This generator expects " +
                    $"{ExpectedSourceWidth}x{ExpectedSourceHeight}.");

                Console.Error.WriteLine(
                    $"Actual image size: " +
                    $"{sourceBitmap.Width}x{sourceBitmap.Height}");

                return 1;
            }

            PixelBuffer source =
                PixelBuffer.FromBitmap(sourceBitmap);

            RecreateOutputDirectory(outputDirectory);

            Console.WriteLine();
            Console.WriteLine("Note: Photorealistic fish frames are generated via AquariumSpriteGenerator\\PhotoFishAnimator.py.");

            Console.WriteLine();
            Console.WriteLine("Generating reef sprites...");

            ExportReefs(
                source,
                outputDirectory);

            Console.WriteLine();
            Console.WriteLine("Generating bubbles...");

            ExportBubbles(outputDirectory);
            ExportManifest(outputDirectory);
            ExportReadme(outputDirectory);

            Console.WriteLine();
            Console.WriteLine("Completed:");
            Console.WriteLine(Path.GetFullPath(outputDirectory));
            Console.WriteLine();

            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("Generation failed:");
            Console.Error.WriteLine(exception);
            Console.Error.WriteLine();

            return 1;
        }
    }

    private static void ExportCreature(
        PixelBuffer source,
        CreatureDefinition definition,
        string outputDirectory)
    {
        PixelBuffer extracted = ExtractSubject(
            source,
            definition.SourceBounds,
            ExtractionOptions.Fish);

        PixelBuffer? finLayer = null;
        PixelBuffer bodyLayer = extracted.Clone();

        if (definition.SideFin is not null)
        {
            byte[] finMask = CreatePolygonMask(
                extracted.Width,
                extracted.Height,
                definition.SideFin.Points);

            if (definition.SideFin.SynthesizedBaseColor is Color32 baseColor &&
                definition.SideFin.SynthesizedRayColor is Color32 rayColor)
            {
                /*
                 * Synthesize a translucent, ray-shaded pectoral fin over the
                 * intact body so crisp body stripes/spots are never smeared.
                 */
                finLayer = CreateSynthesizedFinLayer(
                    extracted.Width,
                    extracted.Height,
                    finMask,
                    definition.SideFin.Pivot,
                    baseColor,
                    rayColor);
            }
            else
            {
                finLayer = CreateMaskedLayer(
                    extracted,
                    finMask);

                /*
                 * Remove the fixed side fin and reconstruct the covered body.
                 * This prevents a stationary duplicate from remaining beneath
                 * the animated fin.
                 */
                bodyLayer = RemoveFinAndReconstructBody(
                    extracted,
                    finMask,
                    definition.FacesRight);
            }
        }

        string creatureDirectory = Path.Combine(
            outputDirectory,
            "Fish",
            definition.Name);

        Directory.CreateDirectory(creatureDirectory);

        for (int frameIndex = 0;
             frameIndex < definition.FrameCount;
             frameIndex++)
        {
            float phase =
                frameIndex /
                (float)definition.FrameCount *
                MathF.Tau;

            PixelBuffer frame = definition.Style switch
            {
                AnimationStyle.NormalFish =>
                    RenderNormalFishFrame(
                        bodyLayer,
                        finLayer,
                        definition,
                        phase),

                AnimationStyle.Triggerfish =>
                    RenderTriggerfishFrame(
                        bodyLayer,
                        finLayer,
                        definition,
                        phase),

                AnimationStyle.Stingray =>
                    RenderStingrayFrame(
                        bodyLayer,
                        phase),

                _ => throw new InvalidOperationException(
                    "Unknown animation style.")
            };

            ClearLowAlpha(
                frame,
                MinimumVisibleAlpha);

            using Bitmap bitmap = frame.ToBitmap();

            bitmap.Save(
                Path.Combine(
                    creatureDirectory,
                    $"frame-{frameIndex:00}.png"),
                ImageFormat.Png);
        }

        /*
         * Preview uses the center pose rather than an extreme pose.
         */
        PixelBuffer preview = definition.Style switch
        {
            AnimationStyle.NormalFish =>
                RenderNormalFishFrame(
                    bodyLayer,
                    finLayer,
                    definition,
                    0f),

            AnimationStyle.Triggerfish =>
                RenderTriggerfishFrame(
                    bodyLayer,
                    finLayer,
                    definition,
                    0f),

            AnimationStyle.Stingray =>
                RenderStingrayFrame(
                    bodyLayer,
                    0f),

            _ => throw new InvalidOperationException()
        };

        using (Bitmap previewBitmap = preview.ToBitmap())
        {
            previewBitmap.Save(
                Path.Combine(
                    creatureDirectory,
                    "preview.png"),
                ImageFormat.Png);
        }

        Console.WriteLine(
            $"Generated {definition.FrameCount,2} poses: " +
            definition.Name);
    }

    private static PixelBuffer RenderNormalFishFrame(
        PixelBuffer body,
        PixelBuffer? fin,
        CreatureDefinition definition,
        float phase)
    {
        float stroke = MathF.Sin(phase);

        PixelBuffer result = WarpFishBody(
            body,
            definition,
            stroke,
            triggerWave: false,
            phase);

        if (fin is not null &&
            definition.SideFin is not null)
        {
            /*
             * Pectoral fins beat at 2x the body stroke (integer multiple of
             * 2*pi so the loop wraps seamlessly from the last frame to frame 0).
             */
            DrawFlappingFin(
                result,
                fin,
                definition.SideFin,
                phase * 2f);
        }

        return result;
    }

    private static PixelBuffer RenderTriggerfishFrame(
        PixelBuffer body,
        PixelBuffer? fin,
        CreatureDefinition definition,
        float phase)
    {
        float stroke = MathF.Sin(phase);

        PixelBuffer result = WarpFishBody(
            body,
            definition,
            stroke,
            triggerWave: true,
            phase);

        if (fin is not null &&
            definition.SideFin is not null)
        {
            DrawFlappingFin(
                result,
                fin,
                definition.SideFin,
                phase * 2f);
        }

        return result;
    }

    private static PixelBuffer WarpFishBody(
        PixelBuffer source,
        CreatureDefinition definition,
        float stroke,
        bool triggerWave,
        float phase)
    {
        int outputWidth =
            source.Width + FramePadding * 2;

        int outputHeight =
            source.Height + FramePadding * 2;

        PixelBuffer output = new(
            outputWidth,
            outputHeight);

        float hingeX =
            definition.TailHingeX;

        float rearDistance = definition.FacesRight
            ? Math.Max(1f, hingeX)
            : Math.Max(
                1f,
                source.Width - 1f - hingeX);

        float centerY =
            source.Height * 0.52f;

        for (int destinationY = 0;
             destinationY < outputHeight;
             destinationY++)
        {
            for (int destinationX = 0;
                 destinationX < outputWidth;
                 destinationX++)
            {
                float localX =
                    destinationX - FramePadding;

                float localY =
                    destinationY - FramePadding;

                float rearProgress = definition.FacesRight
                    ? (hingeX - localX) / rearDistance
                    : (localX - hingeX) / rearDistance;

                rearProgress = Math.Clamp(
                    rearProgress,
                    0f,
                    1f);

                float flexibleProgress =
                    SmoothStep(rearProgress);

                /*
                 * The complete rear body bends continuously. No tail piece
                 * is cut out, so there is no rotating seam at the tail root.
                 */
                float tailOffsetY =
                    stroke *
                    definition.TailAmplitude *
                    flexibleProgress *
                    flexibleProgress;

                float bodyFlexOffset =
                    stroke *
                    definition.BodyFlex *
                    MathF.Sin(
                        flexibleProgress *
                        MathF.PI);

                float compression =
                    1f -
                    definition.TailCompression *
                    MathF.Abs(stroke) *
                    flexibleProgress;

                compression = Math.Max(
                    compression,
                    0.68f);

                float sourceX;

                if (rearProgress > 0f)
                {
                    sourceX =
                        hingeX +
                        (localX - hingeX) /
                        compression;
                }
                else
                {
                    sourceX = localX;
                }

                float sourceY =
                    localY -
                    tailOffsetY -
                    bodyFlexOffset;

                if (triggerWave)
                {
                    float normalizedX =
                        sourceX /
                        Math.Max(
                            1f,
                            source.Width - 1f);

                    float edgeDistance =
                        MathF.Abs(
                            sourceY - centerY) /
                        Math.Max(
                            1f,
                            source.Height * 0.5f);

                    /*
                     * Only pixels close to the upper and lower silhouette
                     * receive the traveling triggerfish fin wave.
                     */
                    float edgeWeight = SmoothStep(
                        Math.Clamp(
                            (edgeDistance - 0.42f) / 0.48f,
                            0f,
                            1f));

                    float rearBias = definition.FacesRight
                        ? 1f - normalizedX
                        : normalizedX;

                    rearBias = SmoothStep(
                        Math.Clamp(
                            rearBias * 1.45f,
                            0f,
                            1f));

                    float wave = MathF.Sin(
                        phase * 2f -
                        normalizedX *
                        MathF.Tau *
                        1.35f);

                    sourceY -=
                        wave *
                        3.8f *
                        edgeWeight *
                        rearBias;
                }

                Color32 sampled =
                    source.SampleBilinear(
                        sourceX,
                        sourceY);

                output.Set(
                    destinationX,
                    destinationY,
                    sampled);
            }
        }

        return output;
    }

    private static void DrawFlappingFin(
        PixelBuffer destination,
        PixelBuffer fin,
        SideFinDefinition definition,
        float phase)
    {
        float stroke = MathF.Sin(phase);

        /*
         * 0 = fin tucked flat against the body, 1 = swung outward toward viewer.
         * In side profile, hinging outward along the vertical gill line
         * foreshortens horizontal width (scaleX) while keeping height nearly
         * constant (scaleY) and locking the gill root in place.
         */
        float outward = 0.5f - 0.5f * MathF.Cos(phase);

        float scaleX = 1.0f - 0.42f * outward;
        float scaleY = 1.0f - 0.10f * outward;

        float angleDegrees =
            stroke *
            definition.MaximumAngle;

        float angle =
            angleDegrees *
            MathF.PI /
            180f;

        float cosineAngle =
            MathF.Cos(angle);

        float sineAngle =
            MathF.Sin(angle);

        float pivotX =
            definition.Pivot.X;

        float pivotY =
            definition.Pivot.Y;

        float offsetX = FramePadding;
        float offsetY = FramePadding;

        float lighting = 1.0f - 0.16f * outward;

        int centerX = (int)MathF.Round(offsetX + pivotX);
        int centerY = (int)MathF.Round(offsetY + pivotY);
        const int searchRadius = 36;
        int minX = Math.Max(0, centerX - searchRadius);
        int maxX = Math.Min(destination.Width - 1, centerX + searchRadius);
        int minY = Math.Max(0, centerY - searchRadius);
        int maxY = Math.Min(destination.Height - 1, centerY + searchRadius);

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                float transformedX =
                    x - offsetX - pivotX;

                float transformedY =
                    y - offsetY - pivotY;

                /*
                 * Inverse rotation around the anchored gill root.
                 */
                float rotatedX =
                    transformedX * cosineAngle +
                    transformedY * sineAngle;

                float rotatedY =
                    -transformedX * sineAngle +
                    transformedY * cosineAngle;

                float sourceX =
                    rotatedX /
                    scaleX +
                    pivotX;

                float sourceY =
                    rotatedY /
                    scaleY +
                    pivotY;

                Color32 finPixel =
                    fin.SampleBilinear(
                        sourceX,
                        sourceY);

                if (finPixel.A == 0)
                {
                    continue;
                }

                finPixel = finPixel.WithBrightness(
                    lighting);

                destination.Blend(
                    x,
                    y,
                    finPixel);
            }
        }
    }

    private static PixelBuffer RenderStingrayFrame(
        PixelBuffer source,
        float phase)
    {
        int outputWidth = source.Width + FramePadding * 2;
        int outputHeight = source.Height + FramePadding * 2;

        PixelBuffer output = new(outputWidth, outputHeight);

        /*
         * Crop geometry (226 x 108), ray seen from above, facing left:
         *
         *   x ~0..30    head (eyes, snout)  -> fully static
         *   x ~0..132   disc (diamond-shaped body with wings)
         *   x ~132..226 tail whip
         *   y ~52       disc horizontal centerline (spine)
         *
         * Stingrays swim by sending a traveling undulation wave through
         * their pectoral fins (wings). From a top-down view:
         *
         *   1) The wave travels front-to-back along the disc
         *   2) Wings flex UP (toward centerline) and DOWN (away from centerline)
         *      in alternating phases — this is the "flap"
         *   3) When a wing segment angles upward, it foreshortens horizontally
         *      (compression along the disc axis)
         *   4) The body centerline stays rigid; only the wings undulate
         *   5) The tail whips with a phase-delayed traveling wave
         *
         * We use a forward warp: for each output pixel, compute where it
         * came from in the source by inverting the deformation.
         */
        const float discCenterY = 52f;
        const float headEndX = 30f;    // head is fully static left of this
        const float headFadeX = 25f;   // motion ramps in over this span
        const float tailStartX = 132f; // tail begins here
        const float discStartX = 0f;   // wing phase spans the full disc

        // Wing span at front and back of the disc (half-height from centerline)
        const float wingHalfSpanFront = 22f;
        const float wingHalfSpanBack = 52f;

        // Wing flap parameters
        const float wingAmplitude = 14f;  // max vertical displacement at wing tips
        const float discWaveNumber = 2.8f; // radians of phase across the disc
        const float wingCompression = 0.18f; // horizontal squeeze when wing is angled

        // Tail whip parameters
        const float tailAmplitude = 8f;
        const float tailWaveLength = 5.0f;

        // Gentle body bob — the whole disc dips slightly with each stroke
        const float bodyBobAmplitude = 2.0f;

        for (int destinationY = 0;
             destinationY < outputHeight;
             destinationY++)
        {
            for (int destinationX = 0;
                 destinationX < outputWidth;
                 destinationX++)
            {
                float localX = destinationX - FramePadding;
                float localY = destinationY - FramePadding;

                /*
                 * HEAD LOCK: 0 over the head, ramping to 1 behind it.
                 * Everything is multiplied by this, so the head and eyes
                 * are pixel-identical in every frame.
                 */
                float headProtect = SmoothStep(
                    Math.Clamp(
                        (localX - headEndX) / headFadeX,
                        0f,
                        1f));

                /*
                 * TAIL BLEND: 0 on the disc, 1 at the tail tip.
                 */
                float tailSpan = Math.Max(
                    1f,
                    source.Width - 1f - tailStartX);

                float tailProgress = Math.Clamp(
                    (localX - tailStartX) / tailSpan,
                    0f,
                    1f);

                float tailWeight = SmoothStep(tailProgress);

                /*
                 * DISC POSITION: normalized 0..1 front-to-back across the disc.
                 */
                float discSpan = Math.Max(1f, tailStartX - discStartX);
                float localDiscProgress = Math.Clamp(
                    (localX - discStartX) / discSpan,
                    0f,
                    1f);

                /*
                 * WING MEMBERSHIP: vertical distance from the disc centerline.
                 * 0 on the spine (no motion), 1 at the wing tips (full motion).
                 *
                 * The disc is diamond-shaped: narrow at the front, wide at the
                 * back. Interpolate the wing half-span so the front of the lobes
                 * gets the same envelope as the back.
                 */
                float effectiveWingHalfSpan =
                    wingHalfSpanFront +
                    (wingHalfSpanBack - wingHalfSpanFront) *
                    localDiscProgress;

                float spanProgress = Math.Clamp(
                    MathF.Abs(localY - discCenterY) /
                    effectiveWingHalfSpan,
                    0f,
                    1f);

                // Cubic envelope: spine stays stiff, outer wing gets full motion
                float wingEnvelope =
                    spanProgress *
                    spanProgress *
                    spanProgress;

                /*
                 * Which wing: +1 below the centerline, -1 above it.
                 * This makes the two wings move symmetrically.
                 */
                float wingSign =
                    localY >= discCenterY ? 1f : -1f;

                /*
                 * WING FLAP: a traveling wave moving front-to-back.
                 *
                 * The sin produces a smooth oscillation. At any given x position
                 * along the disc, the wing goes up and down sinusoidally. The
                 * wave travels because phase decreases with localDiscProgress.
                 *
                 * When the wing goes UP (angles toward the viewer from above),
                 * it foreshortens — appearing narrower. This is the compression
                 * effect. We apply it as a horizontal offset.
                 */
                float flapWave = MathF.Sin(
                    phase - localDiscProgress * discWaveNumber);

                // Vertical displacement: wings flex up/down from centerline
                float wingOffsetY =
                    flapWave *
                    wingAmplitude *
                    wingEnvelope *
                    wingSign *
                    headProtect;

                // Horizontal compression: wing foreshortens when angled
                // Positive flapWave = wing going up = compress toward centerline
                float wingOffsetX =
                    flapWave *
                    wingCompression *
                    effectiveWingHalfSpan *
                    localDiscProgress *
                    wingEnvelope *
                    headProtect;

                /*
                 * BODY BOB: the entire disc dips slightly with each stroke.
                 * This gives the stingray a gentle undulating feel as it
                 * "flies" through the water. Only affects the disc, not the head.
                 */
                float bodyBob =
                    MathF.Sin(phase) *
                    bodyBobAmplitude *
                    headProtect;

                /*
                 * TAIL WHIP: traveling wave, zero at the root, growing
                 * quadratically toward the tip.
                 * Phase is synced to continue from the rear of the disc.
                 */
                float tailOffsetY =
                    MathF.Sin(
                        phase - discWaveNumber +
                        tailProgress * tailWaveLength) *
                    tailAmplitude *
                    tailProgress *
                    tailProgress;

                /*
                 * Combine: wings on the disc, tail on the tail.
                 * Both are near-zero at the junction so there's no seam.
                 */
                float totalOffsetY =
                    (wingOffsetY + bodyBob) * (1f - tailWeight) +
                    tailOffsetY * tailWeight;

                float totalOffsetX =
                    wingOffsetX * (1f - tailWeight);

                Color32 sampled = source.SampleBilinear(
                    localX - totalOffsetX,
                    localY - totalOffsetY);

                output.Set(
                    destinationX,
                    destinationY,
                    sampled);
            }
        }

        return output;
    }

    private static PixelBuffer RemoveFinAndReconstructBody(
        PixelBuffer source,
        byte[] mask,
        bool facesRight)
    {
        PixelBuffer result =
            source.Clone();

        int preferredDirection =
            facesRight
                ? 1
                : -1;

        for (int y = 0;
             y < source.Height;
             y++)
        {
            for (int x = 0;
                 x < source.Width;
                 x++)
            {
                int position =
                    y * source.Width + x;

                if (mask[position] < 24)
                {
                    continue;
                }

                Color32 replacement =
                    FindBodyReplacement(
                        source,
                        mask,
                        x,
                        y,
                        preferredDirection);

                float maskAlpha =
                    mask[position] / 255f;

                Color32 original =
                    source.Get(x, y);

                result.Set(
                    x,
                    y,
                    Color32.Lerp(
                        original,
                        replacement,
                        maskAlpha));
            }
        }

        return result;
    }

    private static Color32 FindBodyReplacement(
        PixelBuffer source,
        byte[] mask,
        int x,
        int y,
        int preferredDirection)
    {
        float sumR = 0f, sumG = 0f, sumB = 0f, sumA = 0f, totalWeight = 0f;

        void SampleDirection(int dx, int dy, int maxDistance, float bias)
        {
            for (int distance = 1; distance <= maxDistance; distance++)
            {
                int sx = x + dx * distance;
                int sy = y + dy * distance;

                if (sx < 0 || sx >= source.Width || sy < 0 || sy >= source.Height)
                    break;

                int position = sy * source.Width + sx;
                Color32 candidate = source.Get(sx, sy);

                if (mask[position] < 16 && candidate.A >= MinimumVisibleAlpha)
                {
                    float weight = bias / (distance + 0.5f);
                    sumR += candidate.R * weight;
                    sumG += candidate.G * weight;
                    sumB += candidate.B * weight;
                    sumA += candidate.A * weight;
                    totalWeight += weight;
                    break;
                }
            }
        }

        // Prefer body-side (rearward of gill) and vertical neighbors over gill/cheek side.
        SampleDirection(-preferredDirection, 0, 28, 1.4f);
        SampleDirection(0, -1, 22, 1.0f);
        SampleDirection(0, 1, 22, 1.0f);
        SampleDirection(preferredDirection, 0, 16, 0.35f);

        if (totalWeight <= 0f)
            return source.Get(x, y);

        return new Color32(
            (byte)Math.Clamp((int)MathF.Round(sumR / totalWeight), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(sumG / totalWeight), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(sumB / totalWeight), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(sumA / totalWeight), 0, 255));
    }

    private static PixelBuffer CreateSynthesizedFinLayer(
        int width,
        int height,
        byte[] mask,
        PointF pivot,
        Color32 baseColor,
        Color32 rayColor)
    {
        PixelBuffer result = new(width, height);

        float maxRadius = 1f;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (mask[y * width + x] < MinimumVisibleAlpha) continue;
                float dx = x - pivot.X;
                float dy = y - pivot.Y;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                if (dist > maxRadius) maxRadius = dist;
            }
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte maskAlpha = mask[y * width + x];
                if (maskAlpha < MinimumVisibleAlpha) continue;

                float dx = x - pivot.X;
                float dy = y - pivot.Y;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                float radial = Math.Clamp(dist / maxRadius, 0f, 1f);
                float angle = MathF.Atan2(dy, dx);

                // Subtle radial fin rays fanning out from the gill root.
                float rayWave = 0.5f + 0.5f * MathF.Cos(angle * 22f);
                float rayStrength = rayWave * rayWave * (0.35f + 0.65f * radial);

                // Denser near the gill root, gently translucent toward the trailing tip.
                float tipFade = 1.0f - 0.35f * radial * radial;
                Color32 blended = Color32.Lerp(baseColor, rayColor, rayStrength * 0.75f);

                int finalAlpha = (int)MathF.Round(blended.A * (maskAlpha / 255f) * tipFade);
                if (finalAlpha < MinimumVisibleAlpha) continue;

                result.Set(x, y, new Color32(
                    blended.R,
                    blended.G,
                    blended.B,
                    (byte)Math.Clamp(finalAlpha, 0, 255)));
            }
        }

        return result;
    }

    private static PixelBuffer CreateMaskedLayer(
        PixelBuffer source,
        byte[] mask)
    {
        PixelBuffer result = new(
            source.Width,
            source.Height);

        for (int y = 0;
             y < source.Height;
             y++)
        {
            for (int x = 0;
                 x < source.Width;
                 x++)
            {
                int position =
                    y * source.Width + x;

                Color32 color =
                    source.Get(x, y);

                color.A = (byte)(
                    color.A *
                    mask[position] /
                    255);

                if (color.A <
                    MinimumVisibleAlpha)
                {
                    color = Color32.Transparent;
                }

                result.Set(
                    x,
                    y,
                    color);
            }
        }

        return result;
    }

    private static byte[] CreatePolygonMask(
        int width,
        int height,
        PointF[] points)
    {
        using var bitmap = new Bitmap(
            width,
            height,
            PixelFormat.Format32bppArgb);

        using (Graphics graphics =
               Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);

            graphics.SmoothingMode =
                SmoothingMode.AntiAlias;

            graphics.PixelOffsetMode =
                PixelOffsetMode.HighQuality;

            using var path =
                new GraphicsPath();

            path.AddClosedCurve(
                points,
                tension: 0.05f);

            using var brush =
                new SolidBrush(Color.White);

            graphics.FillPath(
                brush,
                path);
        }

        PixelBuffer buffer =
            PixelBuffer.FromBitmap(bitmap);

        byte[] result =
            new byte[width * height];

        for (int y = 0;
             y < height;
             y++)
        {
            for (int x = 0;
                 x < width;
                 x++)
            {
                result[y * width + x] =
                    buffer.Get(x, y).A;
            }
        }

        return result;
    }

    private static PixelBuffer ExtractSubject(
        PixelBuffer source,
        Rectangle bounds,
        ExtractionOptions options)
    {
        if (bounds.Left < 0 ||
            bounds.Top < 0 ||
            bounds.Right > source.Width ||
            bounds.Bottom > source.Height)
        {
            throw new ArgumentOutOfRangeException(
                nameof(bounds),
                $"Crop {bounds} is outside the source image.");
        }

        PixelBuffer result = source.Crop(bounds);

        RemoveBorderConnectedBackground(result, options);

        switch (options.ComponentPolicy)
        {
            case ComponentPolicy.LargestBridged:
                KeepLargestBridgedComponent(
                    result,
                    options.ComponentBridgeRadius);
                break;

            case ComponentPolicy.MinimumSize:
                RemoveSmallOpaqueComponents(
                    result,
                    options.MinimumComponentPixels);
                break;
        }

        if (options.RemoveDarkFringe)
        {
            RemoveDarkEdgeFringe(result);
        }

        ClearLowAlpha(result, MinimumVisibleAlpha);

        return result;
    }

    private static void RemoveBorderConnectedBackground(
        PixelBuffer image,
        ExtractionOptions options)
    {
        int width = image.Width;
        int height = image.Height;
        int count = width * height;

        bool[] visited =
            new bool[count];

        Queue<int> queue = new();

        void TryAdd(int x, int y)
        {
            if (x < 0 ||
                y < 0 ||
                x >= width ||
                y >= height)
            {
                return;
            }

            int position =
                y * width + x;

            if (visited[position])
            {
                return;
            }

            visited[position] = true;

            if (!IsBackground(
                    image.Get(x, y),
                    options))
            {
                return;
            }

            queue.Enqueue(position);
        }

        for (int x = 0;
             x < width;
             x++)
        {
            TryAdd(x, 0);
            TryAdd(x, height - 1);
        }

        for (int y = 1;
             y < height - 1;
             y++)
        {
            TryAdd(0, y);
            TryAdd(width - 1, y);
        }

        while (queue.Count > 0)
        {
            int position =
                queue.Dequeue();

            int x =
                position % width;

            int y =
                position / width;

            image.Set(
                x,
                y,
                Color32.Transparent);

            TryAdd(x - 1, y);
            TryAdd(x + 1, y);
            TryAdd(x, y - 1);
            TryAdd(x, y + 1);
        }
    }

    private static bool IsBackground(
        Color32 color,
        ExtractionOptions options)
    {
        if (color.A == 0)
            return true;

        int maximum = Math.Max(
            color.R,
            Math.Max(color.G, color.B));

        int minimum = Math.Min(
            color.R,
            Math.Min(color.G, color.B));

        return maximum <= options.BackgroundMaxBrightness &&
               maximum - minimum <= options.BackgroundMaxChroma;
    }

    private static void KeepLargestBridgedComponent(
        PixelBuffer image,
        int bridgeRadius)
    {
        int width = image.Width;
        int height = image.Height;
        int count = width * height;

        bool[] visible = new bool[count];

        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                visible[y * width + x] =
                    image.Get(x, y).A >= MinimumVisibleAlpha;

        /*
         * Dilate visibility so components separated by gaps narrower than
         * (2 * bridgeRadius) merge into one bridged component.
         */
        bool[] bridged = new bool[count];

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (!visible[y * width + x])
                    continue;

                for (int dy = -bridgeRadius; dy <= bridgeRadius; dy++)
                {
                    int ny = y + dy;
                    if (ny < 0 || ny >= height) continue;

                    for (int dx = -bridgeRadius; dx <= bridgeRadius; dx++)
                    {
                        int nx = x + dx;
                        if (nx < 0 || nx >= width) continue;

                        bridged[ny * width + nx] = true;
                    }
                }
            }
        }

        /*
         * Label bridged components; rank them by their VISIBLE pixel count.
         */
        int[] label = new int[count];
        Array.Fill(label, -1);

        Queue<int> queue = new();

        int nextLabel = 0;
        int bestLabel = -1;
        int bestVisible = -1;

        for (int start = 0; start < count; start++)
        {
            if (!bridged[start] || label[start] >= 0)
                continue;

            int visibleCount = 0;

            label[start] = nextLabel;
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                int position = queue.Dequeue();

                if (visible[position])
                    visibleCount++;

                int x = position % width;
                int y = position / width;

                if (x > 0) TryLabel(position - 1);
                if (x < width - 1) TryLabel(position + 1);
                if (y > 0) TryLabel(position - width);
                if (y < height - 1) TryLabel(position + width);
            }

            if (visibleCount > bestVisible)
            {
                bestVisible = visibleCount;
                bestLabel = nextLabel;
            }

            nextLabel++;

            void TryLabel(int position)
            {
                if (bridged[position] && label[position] < 0)
                {
                    label[position] = nextLabel;
                    queue.Enqueue(position);
                }
            }
        }

        if (bestLabel < 0)
            return;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int position = y * width + x;

                if (visible[position] &&
                    label[position] != bestLabel)
                {
                    image.Set(x, y, Color32.Transparent);
                }
            }
        }
    }

    private static void RemoveSmallOpaqueComponents(
        PixelBuffer image,
        int minimumPixels)
    {
        int width = image.Width;
        int height = image.Height;
        int count = width * height;

        bool[] visited = new bool[count];
        Queue<int> queue = new();
        List<int> component = [];

        for (int start = 0; start < count; start++)
        {
            int startX = start % width;
            int startY = start / width;

            if (visited[start] ||
                image.Get(startX, startY).A < MinimumVisibleAlpha)
            {
                continue;
            }

            component.Clear();
            visited[start] = true;
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                int position = queue.Dequeue();
                component.Add(position);

                int x = position % width;
                int y = position / width;

                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;

                        int nx = x + dx;
                        int ny = y + dy;

                        if (nx < 0 || ny < 0 ||
                            nx >= width || ny >= height)
                        {
                            continue;
                        }

                        int next = ny * width + nx;

                        if (!visited[next] &&
                            image.Get(nx, ny).A >= MinimumVisibleAlpha)
                        {
                            visited[next] = true;
                            queue.Enqueue(next);
                        }
                    }
                }
            }

            if (component.Count < minimumPixels)
            {
                foreach (int position in component)
                {
                    image.Set(
                        position % width,
                        position / width,
                        Color32.Transparent);
                }
            }
        }
    }

    private static void RemoveDarkEdgeFringe(
        PixelBuffer image)
    {
        PixelBuffer original = image.Clone();

        for (int y = 1; y < image.Height - 1; y++)
        {
            for (int x = 1; x < image.Width - 1; x++)
            {
                Color32 color = original.Get(x, y);

                if (color.A == 0)
                    continue;

                bool touchesTransparency =
                    original.Get(x - 1, y).A == 0 ||
                    original.Get(x + 1, y).A == 0 ||
                    original.Get(x, y - 1).A == 0 ||
                    original.Get(x, y + 1).A == 0;

                if (!touchesTransparency)
                    continue;

                int maximum = Math.Max(
                    color.R,
                    Math.Max(color.G, color.B));

                if (maximum > 42)
                    continue;

                float darkness =
                    Math.Clamp((42f - maximum) / 42f, 0f, 1f);

                color.A = (byte)(color.A * (1f - darkness * 0.85f));

                if (color.A < 16)
                    color = Color32.Transparent;

                image.Set(x, y, color);
            }
        }
    }

    private static void ClearLowAlpha(
        PixelBuffer image,
        byte threshold)
    {
        for (int y = 0;
             y < image.Height;
             y++)
        {
            for (int x = 0;
                 x < image.Width;
                 x++)
            {
                Color32 color =
                    image.Get(x, y);

                if (color.A >= threshold)
                {
                    continue;
                }

                image.Set(
                    x,
                    y,
                    Color32.Transparent);
            }
        }
    }

    private static void ExportReefs(
        PixelBuffer source,
        string outputDirectory)
    {
        string directory = Path.Combine(
            outputDirectory,
            "Reef");

        Directory.CreateDirectory(directory);

        // Mask out all fish bounding boxes from the source sheet so no fish
        // are captured inside the left or right reef sprites.
        PixelBuffer reefSource = source.Clone();
        const int fishClearMargin = 6;
        foreach (CreatureDefinition creature in Creatures)
        {
            Rectangle b = creature.SourceBounds;
            int x0 = Math.Max(0, b.Left - fishClearMargin);
            int y0 = Math.Max(0, b.Top - fishClearMargin);
            int x1 = Math.Min(reefSource.Width - 1, b.Right + fishClearMargin);
            int y1 = Math.Min(reefSource.Height - 1, b.Bottom + fishClearMargin);

            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    reefSource.Set(x, y, Color32.Transparent);
                }
            }
        }

        PixelBuffer left = ExtractSubject(
            reefSource,
            new Rectangle(0, 250, 680, 550),
            ExtractionOptions.Reef);

        PixelBuffer right = ExtractSubject(
            reefSource,
            new Rectangle(775, 172, 564, 628),
            ExtractionOptions.Reef);

        // Clear residual watermark text along the very bottom 18 rows of reef-right
        for (int y = Math.Max(0, right.Height - 18); y < right.Height; y++)
        {
            for (int x = 0; x < right.Width; x++)
            {
                right.Set(x, y, Color32.Transparent);
            }
        }

        using Bitmap leftBitmap =
            left.ToBitmap();

        using Bitmap rightBitmap =
            right.ToBitmap();

        leftBitmap.Save(
            Path.Combine(
                directory,
                "reef-left.png"),
            ImageFormat.Png);

        rightBitmap.Save(
            Path.Combine(
                directory,
                "reef-right.png"),
            ImageFormat.Png);

        Console.WriteLine("Generated reef-left.png");
        Console.WriteLine("Generated reef-right.png");
    }

    private static void ExportBubbles(
        string outputDirectory)
    {
        string directory = Path.Combine(
            outputDirectory,
            "Bubbles");

        Directory.CreateDirectory(directory);

        int[] sizes =
        [
            12,
            18,
            26,
            36,
            52
        ];

        foreach (int diameter in sizes)
        {
            using Bitmap bitmap =
                CreateBubble(diameter);

            bitmap.Save(
                Path.Combine(
                    directory,
                    $"bubble-{diameter}.png"),
                ImageFormat.Png);
        }

        Console.WriteLine(
            $"Generated {sizes.Length} bubbles");
    }

    private static Bitmap CreateBubble(
        int diameter)
    {
        int size =
            diameter + 12;

        Bitmap result = new(
            size,
            size,
            PixelFormat.Format32bppArgb);

        using Graphics graphics =
            Graphics.FromImage(result);

        graphics.Clear(Color.Transparent);

        graphics.SmoothingMode =
            SmoothingMode.AntiAlias;

        RectangleF bounds = new(
            6,
            6,
            diameter,
            diameter);

        using var outline = new Pen(
            Color.FromArgb(
                165,
                150,
                225,
                255),
            Math.Max(
                1.2f,
                diameter * 0.055f));

        graphics.DrawEllipse(
            outline,
            bounds);

        using var highlight =
            new SolidBrush(
                Color.FromArgb(
                    220,
                    245,
                    255,
                    255));

        graphics.FillEllipse(
            highlight,
            bounds.Left +
            diameter * 0.20f,
            bounds.Top +
            diameter * 0.18f,
            Math.Max(
                2f,
                diameter * 0.15f),
            Math.Max(
                2f,
                diameter * 0.09f));

        return result;
    }

    private static void ExportManifest(
        string outputDirectory)
    {
        var manifest = new
        {
            sourceSize = new
            {
                width = ExpectedSourceWidth,
                height = ExpectedSourceHeight
            },

            frameRate = PlaybackFrameRate,

            animationMode = "retro-cel-deformation",

            fish = Creatures.Select(
                creature => new
                {
                    name = creature.Name,
                    directory =
                        $"Fish/{creature.Name}",
                    frames =
                        creature.FrameCount,
                    frameRate =
                        PlaybackFrameRate,
                    facesRight =
                        creature.FacesRight,
                    nominalScale =
                        creature.NominalScale,
                    speed =
                        creature.Speed,
                    movement =
                        creature.Style ==
                        AnimationStyle.Stingray
                            ? "stingray"
                            : "fish"
                })
                .ToArray(),

            reef = new
            {
                left =
                    "Reef/reef-left.png",
                right =
                    "Reef/reef-right.png"
            },

            bubbles = new[]
            {
                "Bubbles/bubble-12.png",
                "Bubbles/bubble-18.png",
                "Bubbles/bubble-26.png",
                "Bubbles/bubble-36.png",
                "Bubbles/bubble-52.png"
            }
        };

        File.WriteAllText(
            Path.Combine(
                outputDirectory,
                "manifest.json"),
            JsonSerializer.Serialize(
                manifest,
                new JsonSerializerOptions
                {
                    WriteIndented = true
                }));
    }

    private static void ExportReadme(
        string outputDirectory)
    {
        File.WriteAllText(
            Path.Combine(
                outputDirectory,
                "README.md"),
            $"""
            # Aquarium sprites

            Source resolution: {ExpectedSourceWidth}x{ExpectedSourceHeight}
            Playback rate: {PlaybackFrameRate} FPS

            Animation method:

            - Complete rear-body deformation instead of detached tail rotation.
            - Continuous (unquantized) poses for smooth swimming animation.
            - Perspective-compressed side-fin strokes.
            - Traveling dorsal/anal edge waves on triggerfish.
            - Whole-silhouette stingray wing stroke and delayed tip curl.
            - Transparent padding keeps all animated poses aligned.

            The generator does not modify sprites.png.
            """);
    }

    private static Bitmap ConvertToArgb(
        Bitmap source)
    {
        Bitmap result = new(
            source.Width,
            source.Height,
            PixelFormat.Format32bppArgb);

        using Graphics graphics =
            Graphics.FromImage(result);

        graphics.DrawImage(
            source,
            new Rectangle(
                0,
                0,
                result.Width,
                result.Height));

        return result;
    }

    private static void RecreateOutputDirectory(
        string outputDirectory)
    {
        if (Directory.Exists(outputDirectory))
        {
            Directory.Delete(
                outputDirectory,
                recursive: true);
        }

        Directory.CreateDirectory(outputDirectory);

        Directory.CreateDirectory(
            Path.Combine(
                outputDirectory,
                "Fish"));

        Directory.CreateDirectory(
            Path.Combine(
                outputDirectory,
                "Reef"));

        Directory.CreateDirectory(
            Path.Combine(
                outputDirectory,
                "Bubbles"));
    }

    private static float SmoothStep(
        float value)
    {
        value = Math.Clamp(
            value,
            0f,
            1f);

        return value *
               value *
               (3f - 2f * value);
    }

    private static PointF P(
        float x,
        float y)
    {
        return new PointF(x, y);
    }

    private static SideFinDefinition Fin(
        float pivotX,
        float pivotY,
        float maximumAngle,
        PointF[] points)
    {
        return new SideFinDefinition(
            new PointF(
                pivotX,
                pivotY),
            maximumAngle,
            points);
    }

    private static SideFinDefinition TranslucentFin(
        float pivotX,
        float pivotY,
        float maximumAngle,
        Color32 baseColor,
        Color32 rayColor,
        PointF[] points)
    {
        return new SideFinDefinition(
            new PointF(
                pivotX,
                pivotY),
            maximumAngle,
            points,
            baseColor,
            rayColor);
    }

    private enum AnimationStyle
    {
        NormalFish,
        Triggerfish,
        Stingray
    }

    private enum ComponentPolicy
    {
        KeepAll,
        LargestBridged,
        MinimumSize
    }

    private sealed record ExtractionOptions(
        int BackgroundMaxBrightness,
        int BackgroundMaxChroma,
        bool RemoveDarkFringe,
        ComponentPolicy ComponentPolicy,
        int MinimumComponentPixels,
        int ComponentBridgeRadius)
    {
        /*
         * Fish: normal background threshold, but bridge thin transparent
         * cuts (eaten dark stripes) so one fish is one component.
         */
        public static ExtractionOptions Fish { get; } = new(
            BackgroundMaxBrightness: 32,
            BackgroundMaxChroma: 24,
            RemoveDarkFringe: true,
            ComponentPolicy: ComponentPolicy.LargestBridged,
            MinimumComponentPixels: 0,
            ComponentBridgeRadius: 3);

        /*
         * Reefs: only remove genuinely near-black pixels so the dark rock in
         * the middle of the left reef survives. No dark-fringe erosion —
         * reefs sit against dark water, so a soft dark edge is invisible.
         */
        public static ExtractionOptions Reef { get; } = new(
            BackgroundMaxBrightness: 14,
            BackgroundMaxChroma: 10,
            RemoveDarkFringe: false,
            ComponentPolicy: ComponentPolicy.MinimumSize,
            MinimumComponentPixels: 150,
            ComponentBridgeRadius: 0);
    }

    private sealed record CreatureDefinition(
        string Name,
        Rectangle SourceBounds,
        bool FacesRight,
        float NominalScale,
        float Speed,
        AnimationStyle Style,
        int FrameCount,
        float TailHingeX,
        float TailAmplitude,
        float TailCompression,
        float BodyFlex,
        SideFinDefinition? SideFin);

    private sealed record SideFinDefinition(
        PointF Pivot,
        float MaximumAngle,
        PointF[] Points,
        Color32? SynthesizedBaseColor = null,
        Color32? SynthesizedRayColor = null);

    private struct Color32
    {
        public byte B;
        public byte G;
        public byte R;
        public byte A;

        public Color32(byte r, byte g, byte b, byte a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        public static Color32 Transparent =>
            new()
            {
                B = 0,
                G = 0,
                R = 0,
                A = 0
            };

        public readonly Color32 WithBrightness(
            float brightness)
        {
            return new Color32
            {
                B = (byte)Math.Clamp(
                    B * brightness,
                    0f,
                    255f),

                G = (byte)Math.Clamp(
                    G * brightness,
                    0f,
                    255f),

                R = (byte)Math.Clamp(
                    R * brightness,
                    0f,
                    255f),

                A = A
            };
        }

        public static Color32 Lerp(
            Color32 first,
            Color32 second,
            float amount)
        {
            amount = Math.Clamp(
                amount,
                0f,
                1f);

            return new Color32
            {
                B = (byte)(
                    first.B +
                    (second.B - first.B) *
                    amount),

                G = (byte)(
                    first.G +
                    (second.G - first.G) *
                    amount),

                R = (byte)(
                    first.R +
                    (second.R - first.R) *
                    amount),

                A = (byte)(
                    first.A +
                    (second.A - first.A) *
                    amount)
            };
        }
    }

    private sealed class PixelBuffer
    {
        private readonly byte[] pixels;

        public int Width { get; }

        public int Height { get; }

        public PixelBuffer(
            int width,
            int height)
        {
            Width = width;
            Height = height;

            pixels =
                new byte[width * height * 4];
        }

        private PixelBuffer(
            int width,
            int height,
            byte[] pixels)
        {
            Width = width;
            Height = height;
            this.pixels = pixels;
        }

        public static PixelBuffer FromBitmap(
            Bitmap bitmap)
        {
            Rectangle bounds = new(
                0,
                0,
                bitmap.Width,
                bitmap.Height);

            BitmapData data = bitmap.LockBits(
                bounds,
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);

            try
            {
                int rowBytes =
                    bitmap.Width * 4;

                byte[] packed =
                    new byte[
                        bitmap.Width *
                        bitmap.Height *
                        4];

                for (int y = 0;
                     y < bitmap.Height;
                     y++)
                {
                    IntPtr sourcePointer =
                        IntPtr.Add(
                            data.Scan0,
                            y * data.Stride);

                    Marshal.Copy(
                        sourcePointer,
                        packed,
                        y * rowBytes,
                        rowBytes);
                }

                return new PixelBuffer(
                    bitmap.Width,
                    bitmap.Height,
                    packed);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }

        public Bitmap ToBitmap()
        {
            Bitmap bitmap = new(
                Width,
                Height,
                PixelFormat.Format32bppArgb);

            Rectangle bounds = new(
                0,
                0,
                Width,
                Height);

            BitmapData data = bitmap.LockBits(
                bounds,
                ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb);

            try
            {
                int rowBytes =
                    Width * 4;

                for (int y = 0;
                     y < Height;
                     y++)
                {
                    IntPtr destinationPointer =
                        IntPtr.Add(
                            data.Scan0,
                            y * data.Stride);

                    Marshal.Copy(
                        pixels,
                        y * rowBytes,
                        destinationPointer,
                        rowBytes);
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            bitmap.SetResolution(
                96f,
                96f);

            return bitmap;
        }

        public PixelBuffer Clone()
        {
            return new PixelBuffer(
                Width,
                Height,
                (byte[])pixels.Clone());
        }

        public PixelBuffer Crop(
            Rectangle bounds)
        {
            PixelBuffer result = new(
                bounds.Width,
                bounds.Height);

            for (int y = 0;
                 y < bounds.Height;
                 y++)
            {
                for (int x = 0;
                     x < bounds.Width;
                     x++)
                {
                    result.Set(
                        x,
                        y,
                        Get(
                            bounds.X + x,
                            bounds.Y + y));
                }
            }

            return result;
        }

        public Color32 Get(
            int x,
            int y)
        {
            if (x < 0 ||
                y < 0 ||
                x >= Width ||
                y >= Height)
            {
                return Color32.Transparent;
            }

            int index =
                (y * Width + x) * 4;

            return new Color32
            {
                B = pixels[index + 0],
                G = pixels[index + 1],
                R = pixels[index + 2],
                A = pixels[index + 3]
            };
        }

        public void Set(
            int x,
            int y,
            Color32 color)
        {
            if (x < 0 ||
                y < 0 ||
                x >= Width ||
                y >= Height)
            {
                return;
            }

            int index =
                (y * Width + x) * 4;

            pixels[index + 0] = color.B;
            pixels[index + 1] = color.G;
            pixels[index + 2] = color.R;
            pixels[index + 3] = color.A;
        }

        public Color32 SampleBilinear(
            float x,
            float y)
        {
            if (x < -1f ||
                y < -1f ||
                x > Width ||
                y > Height)
            {
                return Color32.Transparent;
            }

            int x0 =
                (int)MathF.Floor(x);

            int y0 =
                (int)MathF.Floor(y);

            int x1 =
                x0 + 1;

            int y1 =
                y0 + 1;

            float amountX =
                x - x0;

            float amountY =
                y - y0;

            Color32 upper = Color32.Lerp(
                Get(x0, y0),
                Get(x1, y0),
                amountX);

            Color32 lower = Color32.Lerp(
                Get(x0, y1),
                Get(x1, y1),
                amountX);

            return Color32.Lerp(
                upper,
                lower,
                amountY);
        }

        public void Blend(
            int x,
            int y,
            Color32 source)
        {
            if (source.A == 0 ||
                x < 0 ||
                y < 0 ||
                x >= Width ||
                y >= Height)
            {
                return;
            }

            Color32 destination =
                Get(x, y);

            float sourceAlpha =
                source.A / 255f;

            float destinationAlpha =
                destination.A / 255f;

            float outputAlpha =
                sourceAlpha +
                destinationAlpha *
                (1f - sourceAlpha);

            if (outputAlpha <= 0f)
            {
                Set(
                    x,
                    y,
                    Color32.Transparent);

                return;
            }

            byte BlendChannel(
                byte sourceChannel,
                byte destinationChannel)
            {
                float value =
                    (sourceChannel *
                     sourceAlpha +
                     destinationChannel *
                     destinationAlpha *
                     (1f - sourceAlpha)) /
                    outputAlpha;

                return (byte)Math.Clamp(
                    value,
                    0f,
                    255f);
            }

            Set(
                x,
                y,
                new Color32
                {
                    B = BlendChannel(
                        source.B,
                        destination.B),

                    G = BlendChannel(
                        source.G,
                        destination.G),

                    R = BlendChannel(
                        source.R,
                        destination.R),

                    A = (byte)Math.Clamp(
                        outputAlpha * 255f,
                        0f,
                        255f)
                });
        }
    }
}
