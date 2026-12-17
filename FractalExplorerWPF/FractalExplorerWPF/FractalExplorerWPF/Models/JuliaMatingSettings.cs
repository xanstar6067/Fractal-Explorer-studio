namespace FractalExplorerWPF.Models;

public sealed record JuliaMatingSettings(double RealA = -1, double ImagA = 0,
    double RealB = JuliaMatingSettings.RabbitReal, double ImagB = JuliaMatingSettings.RabbitImag, int Stage = 12)
{
    public const int MaxStage = 22;
    public const double RabbitReal = -0.12256116687665362;
    public const double RabbitImag = 0.7448617666197442;

    public JuliaMatingSettings Swap() => new(RealB, ImagB, RealA, ImagA, Stage);

    public void Validate()
    {
        if (!Valid(RealA, ImagA) || !Valid(RealB, ImagB) || Stage is < 0 or > MaxStage)
            throw new ArgumentException("Проверьте константы Жюлиа и стадию склейки.");

        static bool Valid(double x, double y) => x is >= -2 and <= 1 && y is >= -1.2 and <= 1.2;
    }
}
