using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;
using FractalExplorerWPF.Core.Rendering;
using FractalExplorerWPF.Core.Rendering.Laboratories;
using FractalExplorerWPF.Models;

// Хеши кадров всех математических лабораторий: побитная сверка до и после правки рендерера.
internal static partial class Program
{
    // Каждая лаборатория в каждом режиме: стартовый вид и пять отклонений от него (заливка и
    // направляющие, анимация, вид, точки пользователя, числовые параметры).
    //
    //   laboratory [--record файл] [--compare файл]
    //
    // Без ключей группа проверяет численные границы зон Хофштадтера и непустые стартовые кадры.
    private static async Task VerifyLaboratoriesAsync(string[] args)
    {
        VerifyHofstadterSpectrum();
        string? record = ReadOption(args, "--record");
        string? compare = ReadOption(args, "--compare");
        string? outDir = ReadOption(args, "--out");
        if (outDir is not null) Directory.CreateDirectory(outDir);
        const int w = 160, h = 120;
        var lines = new List<string>();
        foreach ((string name, MathematicalLaboratoryState state) in LaboratoryCases())
        {
            BitmapSource bitmap = await MathematicalLaboratoryRenderer.RenderBitmapAsync(state, w, h, CancellationToken.None);
            var pixels = new byte[w * h * 4];
            bitmap.CopyPixels(pixels, w * 4, 0);
            if (name.EndsWith("/base"))
            {
                Check(Enumerable.Range(0, w * h).Select(pixel => BitConverter.ToInt32(pixels, pixel * 4)).Distinct().Count() > 1,
                    $"laboratory {name}: кадр однотонный.");
                if (outDir is not null)
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(outDir, name.Replace('/', '_') + ".png"));
                    encoder.Save(file);
                }
            }
            lines.Add($"{name} {w}x{h}:{Convert.ToHexString(SHA256.HashData(pixels))}");
        }

        if (record is not null)
        {
            File.WriteAllLines(record, lines);
            Console.WriteLine($"Записано {lines.Count} кадров лабораторий в {record}.");
        }
        if (compare is not null)
        {
            string[] expected = File.ReadAllLines(compare).Where(line => line.Length > 0).ToArray();
            var differing = lines.Where(line => !expected.Contains(line)).ToList();
            foreach (string line in differing)
                Console.WriteLine($"Кадр отличается от эталона: {line}");
            Check(expected.Length == lines.Count, $"В эталоне {expected.Length} кадров, посчитано {lines.Count}.");
            Check(differing.Count == 0, $"{differing.Count} кадров лабораторий отличаются от эталона {compare}.");
            Console.WriteLine($"Все {lines.Count} кадров лабораторий совпадают с эталоном {compare}.");
        }
        Console.WriteLine($"PASS (laboratory): {lines.Count} кадров всех лабораторий во всех режимах.");
    }

    private static void VerifyHofstadterSpectrum()
    {
        double halfFluxLimit = 2 * Math.Sqrt(2);
        var half = CheckSpectrum(2);
        CheckBand(half[0], -halfFluxLimit, 0, "1/2, нижняя зона");
        CheckBand(half[1], 0, halfFluxLimit, "1/2, верхняя зона");

        double thirdFluxEdge = Math.Sqrt(3);
        var third = CheckSpectrum(3);
        CheckBand(third[0], -1 - thirdFluxEdge, -2, "1/3, нижняя зона");
        CheckBand(third[1], 1 - thirdFluxEdge, thirdFluxEdge - 1, "1/3, средняя зона");
        CheckBand(third[2], 2, 1 + thirdFluxEdge, "1/3, верхняя зона");

        // Эталон 1/60: прямая диагонализация двух циклических матриц Харпера.
        var sixtieth = CheckSpectrum(60);
        CheckBand(sixtieth[29], -0.04293217789305, 0, "1/60, нижняя центральная зона");
        CheckBand(sixtieth[30], 0, 0.04293217789305, "1/60, верхняя центральная зона");
        CheckBand(sixtieth[31], 0.06993668056248, 0.09216457209747, "1/60, зона 32");
        CheckBand(sixtieth[58], 3.69264209117462, 3.69264209117462, "1/60, предпоследняя узкая зона");
        CheckBand(sixtieth[59], 3.89664520229290, 3.89664520229290, "1/60, верхняя узкая зона");
        Check(sixtieth[58].Hi < 3.8 && 3.8 < sixtieth[59].Lo, "Хофштадтер 1/60: E = 3.8 лежит в щели.");
        Console.WriteLine("PASS (Hofstadter): границы зон при потоках 1/2, 1/3 и 1/60.");

        static (double Lo, double Hi)[] CheckSpectrum(int q)
        {
            var bands = HofstadterSpectrum.Calculate(1, q, CancellationToken.None);
            Check(bands.Length == q, $"Хофштадтер 1/{q}: ожидалось {q} зон, получено {bands.Length}.");
            for (int i = 0; i < bands.Length; i++)
            {
                var (lo, hi) = bands[i];
                Check(-4 <= lo && lo <= hi && hi <= 4 && (i == 0 || bands[i - 1].Hi <= lo),
                    $"Хофштадтер 1/{q}: неверный порядок границ зоны {i + 1}.");
                var mirror = bands[bands.Length - 1 - i];
                CheckBand(bands[i], -mirror.Hi, -mirror.Lo, $"1/{q}, симметрия зоны {i + 1}");
            }
            return bands;
        }

        static void CheckBand((double Lo, double Hi) band, double lo, double hi, string name)
        {
            const double tolerance = 1e-10;
            Check(Math.Abs(band.Lo - lo) <= tolerance && Math.Abs(band.Hi - hi) <= tolerance,
                $"Хофштадтер {name}: ожидалось [{lo:R}, {hi:R}], получено [{band.Lo:R}, {band.Hi:R}].");
        }
    }

    private static IEnumerable<(string Name, MathematicalLaboratoryState State)> LaboratoryCases()
    {
        foreach (MathematicalLaboratoryKind kind in Enum.GetValues<MathematicalLaboratoryKind>())
        {
            MathematicalLaboratoryDefinition definition = MathematicalLaboratoryCatalog.GetDefinition(kind);
            for (int mode = 0; mode < definition.Modes.Length; mode++)
            {
                MathematicalLaboratoryState Base()
                {
                    MathematicalLaboratoryState state = MathematicalLaboratoryCatalog.CreateDefaultState(kind);
                    state.Mode = mode;
                    return state;
                }
                string prefix = $"{kind}/{mode}";
                yield return ($"{prefix}/base", Base());

                MathematicalLaboratoryState outline = Base();
                outline.Filled = !outline.Filled;
                outline.ShowGuides = !outline.ShowGuides;
                yield return ($"{prefix}/outline", outline);

                MathematicalLaboratoryState animated = Base();
                animated.Animate = true;
                animated.Phase = 0.37;
                yield return ($"{prefix}/animated", animated);

                MathematicalLaboratoryState view = Base();
                view.Zoom *= 1.7;
                view.ViewCenterX = 0.13;
                view.ViewCenterY = -0.21;
                view.Rotation += 23;
                view.AnchorX = 0.2;
                view.AnchorY = -0.1;
                yield return ($"{prefix}/view", view);

                MathematicalLaboratoryState points = Base();
                points.InputPoints = [new(-0.6, -0.2), new(-0.3, 0.5), new(0.1, 0.65), new(0.55, 0.3), new(0.4, -0.45), new(-0.1, -0.6)];
                yield return ($"{prefix}/points", points);

                MathematicalLaboratoryState values = Base();
                values.PrimaryValue = Math.Clamp(values.PrimaryValue + 3, definition.PrimaryMinimum, definition.PrimaryMaximum);
                values.SecondaryValue = Math.Clamp(values.SecondaryValue + 1, definition.SecondaryMinimum, definition.SecondaryMaximum);
                values.TertiaryValue = Math.Clamp(values.TertiaryValue + 1, definition.TertiaryMinimum, definition.TertiaryMaximum);
                values.Parameter = Math.Clamp(values.Parameter * 1.3, definition.ParameterMinimum, definition.ParameterMaximum);
                yield return ($"{prefix}/values", values);
            }
        }
    }
}
