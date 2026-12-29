#nullable enable
#pragma warning disable CS8600, CS8601, CS8602, CS8603, CS8604, CS8605, CS8618, CS8625, CS8629, CS8714
using System.Globalization;
using System.Text;
using System.Text.Json;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.VspChecks;

/// <summary>
/// Ported from the removed legacy AnalyzeShots.ps1: reads the BMP captures and checks the sky band, the blue player mesh,
/// the top-lit shading and the interface panel, plus the sky-material colour swap across shots.
/// The image is downscaled to 320x180 by averaging the source block of each scan pixel (the same
/// measurement the System.Drawing DrawImage pass produced).
/// </summary>
public sealed class ShotAssertStepHandler : StepHandlerBase
{
    public override string Kind => "vsp_shot_assert";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("directory", "paths", "pattern", "expect_sky_material_replacement");
        string directory = options.GetStringOrNull("directory") is { } configured
            ? options.ResolvePath(configured) : null;
        IReadOnlyList<string> configuredPaths = options.GetStringList("paths");
        var files = new List<string>();
        if (configuredPaths.Count > 0)
        {
            foreach (string path in configuredPaths) files.Add(options.ResolvePath(path));
        }
        else
        {
            if (directory is null) throw new StepOptionException("Option 'directory' or 'paths' is required.");
            string pattern = options.GetStringOrNull("pattern") ?? "shot*.bmp";
            if (Directory.Exists(directory))
            {
                files.AddRange(Directory.EnumerateFiles(directory, pattern, SearchOption.TopDirectoryOnly)
                    .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase));
            }
        }
        bool expectSwap = options.GetBool("expect_sky_material_replacement", false);
        cancellationToken.ThrowIfCancellationRequested();
        if (files.Count == 0)
        {
            return Task.FromResult(StepOutcome.Failure(
                "The acceptance run captured no frames.",
                [new CheckResult("the acceptance run captured frames", false,
                    $"No frame matched under '{directory ?? "(paths)"}'.")]));
        }

        var rows = new List<ShotRow>();
        foreach (string file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(file))
                return Task.FromResult(StepOutcome.Failure("A configured capture is missing.",
                    [new CheckResult("capture file exists: " + Path.GetFileName(file), false, file)]));
            rows.Add(Analyze(file));
        }

        var checks = new List<CheckResult>();
        foreach (ShotRow row in rows)
        {
            checks.Add(new CheckResult($"{row.Name}: the engine's sky is drawn (bright, coloured top band)",
                row.SkyBandPixels > 0 && row.MeanSkyLuminance > 60.0 && row.MeanSkySaturation > 0.20));
            checks.Add(new CheckResult($"{row.Name}: the player is on screen", row.PlayerPixels > 300));
            checks.Add(new CheckResult(
                $"{row.Name}: the player material is blue (saturation {Num(row.MeanPlayerSaturation)}, channel spread {Num(row.MeanPlayerChannelSpread)})",
                row.MeanPlayerSaturation > 0.65 && row.MeanPlayerChannelSpread > 55.0));
            checks.Add(new CheckResult($"{row.Name}: the top of the player is brighter than the sides",
                row.MeanTopLuminance > row.MeanBottomLuminance * 1.3 && row.MeanTopLuminance > 60));
            checks.Add(new CheckResult($"{row.Name}: the interface panel is drawn", row.InterfacePixels > 400));
        }
        if (rows.Count >= 2 && expectSwap)
        {
            ShotRow first = rows[0];
            ShotRow last = rows[^1];
            checks.Add(new CheckResult($"the engine's default sky is blue (red-blue balance {Num(first.SkyBlueLead)})",
                first.SkyBlueLead > 20.0));
            checks.Add(new CheckResult($"the game's sky material replaced it (red-blue balance {Num(last.SkyBlueLead)})",
                last.SkyBlueLead < -20.0));
        }

        string metrics = JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true });
        Directory.CreateDirectory(invocation.CaseArtifactDirectory);
        File.WriteAllText(Path.Combine(invocation.CaseArtifactDirectory, "shot-metrics.json"), metrics, new UTF8Encoding(false));
        return Task.FromResult(FromChecks($"{checks.Count} shot check(s) passed for {rows.Count} frame(s).", checks,
            new Dictionary<string, object?>
            {
                ["count"] = rows.Count, ["first"] = rows[0].Name, ["last"] = rows[^1].Name,
            }));
    }

    private static string Num(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static ShotRow Analyze(string path)
    {
        BmpImage image = BmpImage.Load(path);
        const int scanWidth = 320, scanHeight = 180;
        int playerPixelCount = 0, interfacePixelCount = 0, skyPixelCount = 0, skyBandPixelCount = 0;
        double playerSaturationSum = 0.0, playerChannelSpreadSum = 0.0, skySaturationSum = 0.0, skyLuminanceSum = 0.0;
        double skyRedSum = 0.0, skyGreenSum = 0.0, skyBlueSum = 0.0;
        int playerMinY = scanHeight, playerMaxY = -1;
        var playerLuminance = new List<double>();
        var playerY = new List<int>();
        for (int y = 0; y < scanHeight; y++)
        {
            for (int x = 0; x < scanWidth; x++)
            {
                image.Sample(x, y, scanWidth, scanHeight, out double r, out double g, out double b);
                double maxChannel = Math.Max(r, Math.Max(g, b));
                double minChannel = Math.Min(r, Math.Min(g, b));
                double saturation = maxChannel > 0 ? (maxChannel - minChannel) / maxChannel : 0.0;
                bool isInterfaceRegion = x < 110 && y < 90;
                bool isSkyRegion = y < 10 && x >= 120;
                if (isInterfaceRegion)
                {
                    double luminance = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    if (luminance > 25.0 && saturation < 0.30) interfacePixelCount++;
                    if (b > 100 && b - r > 60 && g > r) interfacePixelCount++;
                }
                if (isSkyRegion)
                {
                    skyRedSum += r; skyGreenSum += g; skyBlueSum += b;
                    skySaturationSum += saturation;
                    skyLuminanceSum += 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    skyBandPixelCount++;
                    if (b > 100 && b - r > 25 && b >= g) skyPixelCount++;
                }
                if (!isInterfaceRegion && x >= 110 && x < 214 && y >= 40 && y < 140
                    && b - r > 35 && b > g && g > r && b > 1.7 * r)
                {
                    playerPixelCount++;
                    playerSaturationSum += saturation;
                    playerChannelSpreadSum += maxChannel - minChannel;
                    if (y < playerMinY) playerMinY = y;
                    if (y > playerMaxY) playerMaxY = y;
                    playerLuminance.Add(0.2126 * r + 0.7152 * g + 0.0722 * b);
                    playerY.Add(y);
                }
            }
        }

        double meanTop = 0, meanBottom = 0;
        if (playerPixelCount > 0)
        {
            int midY = (int)Math.Floor((playerMinY + playerMaxY) / 2.0);
            double topSum = 0, bottomSum = 0; int topCount = 0, bottomCount = 0;
            for (int i = 0; i < playerLuminance.Count; i++)
            {
                if (playerY[i] < midY) { topSum += playerLuminance[i]; topCount++; }
                else { bottomSum += playerLuminance[i]; bottomCount++; }
            }
            if (topCount > 0) meanTop = topSum / topCount;
            if (bottomCount > 0) meanBottom = bottomSum / bottomCount;
        }
        double meanSkyRed = skyBandPixelCount > 0 ? skyRedSum / skyBandPixelCount : 0;
        double meanSkyBlue = skyBandPixelCount > 0 ? skyBlueSum / skyBandPixelCount : 0;
        return new ShotRow
        {
            Name = Path.GetFileName(path),
            PlayerPixels = playerPixelCount,
            MeanPlayerSaturation = playerPixelCount > 0 ? Math.Round(playerSaturationSum / playerPixelCount, 3) : 0,
            MeanPlayerChannelSpread = playerPixelCount > 0 ? Math.Round(playerChannelSpreadSum / playerPixelCount, 1) : 0,
            MeanTopLuminance = Math.Round(meanTop, 1),
            MeanBottomLuminance = Math.Round(meanBottom, 1),
            InterfacePixels = interfacePixelCount,
            SkyPixels = skyPixelCount,
            SkyBandPixels = skyBandPixelCount,
            MeanSkyLuminance = skyBandPixelCount > 0 ? Math.Round(skyLuminanceSum / skyBandPixelCount, 1) : 0,
            MeanSkySaturation = skyBandPixelCount > 0 ? Math.Round(skySaturationSum / skyBandPixelCount, 3) : 0,
            SkyBlueLead = Math.Round(meanSkyBlue - meanSkyRed, 1),
        };
    }

    private sealed class ShotRow
    {
        public string Name { get; set; } = "";
        public int PlayerPixels { get; set; }
        public double MeanPlayerSaturation { get; set; }
        public double MeanPlayerChannelSpread { get; set; }
        public double MeanTopLuminance { get; set; }
        public double MeanBottomLuminance { get; set; }
        public int InterfacePixels { get; set; }
        public int SkyPixels { get; set; }
        public int SkyBandPixels { get; set; }
        public double MeanSkyLuminance { get; set; }
        public double MeanSkySaturation { get; set; }
        public double SkyBlueLead { get; set; }
    }
}

/// <summary>Minimal BMP reader for the uncompressed 24/32-bit captures the engine writes.</summary>
internal sealed class BmpImage
{
    private readonly byte[] _bytes;
    private readonly int _pixelOffset, _width, _height, _bytesPerPixel, _stride;
    private readonly bool _topDown;

    private BmpImage(byte[] bytes)
    {
        _bytes = bytes;
        if (bytes.Length < 54 || bytes[0] != 'B' || bytes[1] != 'M') throw new InvalidDataException("Not a BMP file.");
        _pixelOffset = BitConverter.ToInt32(bytes, 10);
        int headerSize = BitConverter.ToInt32(bytes, 14);
        if (headerSize < 40) throw new InvalidDataException($"Unsupported BMP header size {headerSize}.");
        _width = BitConverter.ToInt32(bytes, 18);
        int height = BitConverter.ToInt32(bytes, 22);
        _topDown = height < 0;
        _height = Math.Abs(height);
        int bpp = BitConverter.ToUInt16(bytes, 28);
        int compression = BitConverter.ToInt32(bytes, 30);
        if (compression != 0) throw new InvalidDataException("Compressed BMP files are not supported.");
        if (bpp != 32 && bpp != 24) throw new InvalidDataException($"Unsupported BMP bit depth {bpp}.");
        if (_width <= 0 || _height <= 0) throw new InvalidDataException("The BMP has an empty image.");
        _bytesPerPixel = bpp / 8;
        _stride = ((_width * _bytesPerPixel + 3) / 4) * 4;
        if (_pixelOffset + _stride * _height > bytes.Length) throw new InvalidDataException("The BMP pixel data is truncated.");
    }

    public static BmpImage Load(string path) => new(File.ReadAllBytes(path));

    private void Pixel(int x, int y, out double r, out double g, out double b)
    {
        int row = _topDown ? y : _height - 1 - y;
        int offset = _pixelOffset + row * _stride + x * _bytesPerPixel;
        b = _bytes[offset];
        g = _bytes[offset + 1];
        r = _bytes[offset + 2];
    }

    /// <summary>Averages the source block under one scan pixel (box filter).</summary>
    public void Sample(int scanX, int scanY, int scanWidth, int scanHeight, out double r, out double g, out double b)
    {
        int x0 = (int)((long)scanX * _width / scanWidth);
        int x1 = Math.Max(x0 + 1, (int)((long)(scanX + 1) * _width / scanWidth));
        int y0 = (int)((long)scanY * _height / scanHeight);
        int y1 = Math.Max(y0 + 1, (int)((long)(scanY + 1) * _height / scanHeight));
        double sumR = 0, sumG = 0, sumB = 0; int count = 0;
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            Pixel(x, y, out double pr, out double pg, out double pb);
            sumR += pr; sumG += pg; sumB += pb; count++;
        }
        r = sumR / count; g = sumG / count; b = sumB / count;
    }
}
