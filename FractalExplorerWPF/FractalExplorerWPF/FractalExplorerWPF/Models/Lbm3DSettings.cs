using System.Text.Json.Serialization;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Infrastructure.Serialization;

namespace FractalExplorerWPF.Models;

public enum Lbm3DScene { TaylorGreen, Sphere, Cylinder, Torus, Uniform }
public enum Lbm3DView { Vorticity, Speed, Pressure, Deficit }

/// <summary>Все 19 постколлизионных распределений. Сначала направление, затем z, y, x.</summary>
[JsonConverter(typeof(Lbm3DFieldConverter))]
public sealed class Lbm3DField
{
    public const int Directions = 19;
    public int Size { get; }
    public long Step { get; }
    internal float[] Values { get; }
    public ReadOnlySpan<float> Populations => Values;

    internal Lbm3DField(int size, long step, float[] values)
    {
        if (!Lbm3DSettings.IsSupportedSize(size) || step is < 0 or > long.MaxValue / 2 ||
            values.Length != Directions * size * size * size)
            throw new ArgumentException("Неверная сетка или шаг D3Q19.");
        int cells = size * size * size;
        for (int i = 0; i < cells; i++)
        {
            float rho = 0;
            for (int j = i; j < values.Length; j += cells)
            {
                if (!(values[j] >= 0 && values[j] <= 1)) throw new ArgumentException("Недопустимое распределение D3Q19.");
                rho += values[j];
            }
            if (rho is < .5f or > 1.5f) throw new ArgumentException($"Плотность D3Q19 вне допустимых границ (ячейка {i}, ρ = {rho:G5}).");
        }
        Size = size;
        Step = step;
        Values = values;
    }
}

public sealed record Lbm3DSettings : IGpuSimulationSettings
{
    public int Size { get; init; } = 64;
    public Lbm3DScene Scene { get; init; }
    public double Speed { get; init; } = .075;
    public double Viscosity { get; init; } = .018;
    public int WarmupSteps { get; init; } = 120;
    public int StepsPerFrame { get; init; } = 4;
    public Lbm3DView View { get; init; }
    public double Level { get; init; } = .44;
    public int CutAxis { get; init; }
    public double CutPosition { get; init; }
    public bool PlaneOnly { get; init; }
    public bool ShowSolid { get; init; } = true;
    public Lbm3DField? Field { get; init; }
    [JsonIgnore] public Lbm3DVolume? Live { get; init; }

    [JsonIgnore] public string SceneTitle => Scene switch
    {
        Lbm3DScene.TaylorGreen => "Вихрь Тейлора — Грина",
        Lbm3DScene.Sphere => "Сфера",
        Lbm3DScene.Cylinder => "Цилиндр",
        Lbm3DScene.Torus => "Тор",
        _ => "Однородный поток"
    };

    public static bool IsSupportedSize(int n) => n is 32 or 64 or 96;

    public void Validate()
    {
        if (!IsSupportedSize(Size) || !Enum.IsDefined(Scene) || !Enum.IsDefined(View) ||
            !(Speed is >= .02 and <= .09) || !(Viscosity is >= .012 and <= .12) ||
            WarmupSteps is < 0 or > 3000 || StepsPerFrame is < 1 or > 32 ||
            !(Level is >= .01 and <= 1) || CutAxis is < 0 or > 3 || !(CutPosition is >= -1 and <= 1) ||
            Field is not null && Field.Size != Size || Live is not null && Live.Size != Size)
            throw new InvalidOperationException("LBM 3D требует сетку 32³, 64³ или 96³, скорость 0,02–0,09 и вязкость 0,012–0,12.");
    }

    public bool SameEvolution(Lbm3DSettings other) => Size == other.Size && Scene == other.Scene &&
        Speed == other.Speed && Viscosity == other.Viscosity && WarmupSteps == other.WarmupSteps &&
        ReferenceEquals(Field, other.Field);
}
