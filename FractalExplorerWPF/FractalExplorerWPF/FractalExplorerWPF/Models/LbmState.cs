namespace FractalExplorerWPF.Models;

public enum LbmScene { Cylinder, Pair, Screen, Plate, Empty }
public enum LbmView { Curl, Speed, Pressure, Dye }
public enum LbmBackend { Cpu, Gpu }
public enum LbmTool { Wall, Erase, WarmDye, CoolDye }

public sealed record LbmState
{
    public const int DefaultWidth = 216, MinWidth = 64, MaxWidth = 2048;
    public int GridWidth { get; init; } = DefaultWidth;
    public string SaveName { get; init; } = "";
    public DateTime Timestamp { get; init; }
    public LbmScene Scene { get; init; }
    public LbmView View { get; init; }
    public LbmBackend Backend { get; init; }
    public float Speed { get; init; } = .09f;
    public float Viscosity { get; init; } = .012f;
    public long Step { get; init; }
    public byte[] Walls { get; init; } = [];
    // Per site: rest, E, W, S, N, SE, NW, NE, SW, passive dye (little-endian float32).
    public byte[] Field { get; init; } = [];
}
