using System.Numerics;
using FractalExplorerWPF.Core.Rendering3D;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Core.Quantum;

/// <summary>Один расчёт на окно. Шаги идут последовательно в рабочем потоке рендерера.</summary>
public sealed class SchrodingerSimulation : IDisposable
{
    internal int Size { get; private set; }
    internal double Radius => (Size - 1) / 2.0;
    internal double Spacing => 72.0 / Radius;
    internal const double Dt = .6;
    private int Count => Size * Size;

    private sealed record Experiment(QuantumPotential Shape, int Sigma, int Angle, int Width,
        double K, double Height, double X, double Y, int Size, bool UseGpu);

    private Experiment? _experiment;
    private Complex[] _wave = [], _scratch = [], _halfPhase = [], _inverse = [];
    private double[] _potential = [];
    private Complex _offDiagonal;
    private SchrodingerGpuEngine? _gpu;
    private bool _restoreGpuWave;
    internal string? AdapterName => _gpu?.AdapterName;

    internal ReadOnlySpan<Complex> Wave => _wave;
    internal ReadOnlySpan<double> Potential => _potential;
    internal long Step { get; private set; }
    internal double Probability { get; private set; }
    internal double RightProbability { get; private set; }
    internal double MeanX { get; private set; }
    internal double MeanY { get; private set; }
    internal double Peak { get; private set; }

    public void Dispose()
    {
        _gpu?.Dispose();
        _gpu = null;
        _experiment = null;
    }

    private void Resize(int size)
    {
        Size = size;
        _wave = new Complex[Count];
        _halfPhase = new Complex[Count];
        _potential = new double[Count];
        _inverse = new Complex[Size];
        double factor = Dt / (4 * Spacing * Spacing);
        _offDiagonal = new(0, -factor);
        // Прогонка для (I + i Δt Hₓ/2), Hₓ = −Δₓ/2. Та же матрица по Y.
        Complex diagonal = new(1, 2 * factor);
        _inverse[0] = 1 / diagonal;
        for (int i = 1; i < Size; i++)
            _inverse[i] = 1 / (diagonal - _offDiagonal * _offDiagonal * _inverse[i - 1]);
    }

    internal void Calculate(MathematicalLaboratoryState state, CancellationToken token, IProgress<int>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        var settings = state.Schrodinger ?? throw new InvalidOperationException("Нет параметров волнового пакета.");
        var experiment = new Experiment((QuantumPotential)state.Mode, state.PrimaryValue, state.SecondaryValue,
            state.TertiaryValue, state.Parameter, settings.Height, state.AnchorX, state.AnchorY, settings.GridSize, settings.UseGpu);
        if (!SchrodingerSettings.GridSizes.Contains(settings.GridSize) ||
            !Enum.IsDefined(experiment.Shape) || !Enum.IsDefined(settings.Display) ||
            settings.StepsPerFrame is < 1 or > SchrodingerSettings.MaxStepsPerFrame ||
            settings.Step < 0 || experiment.Sigma is < 3 or > 22 ||
            experiment.Width is < 1 or > 21 || experiment.Angle is < -180 or > 180 ||
            !(experiment.K >= 0 && experiment.K <= 1.6 && experiment.Height >= 0 && experiment.Height <= 3 &&
              Math.Abs(experiment.X) <= 1 && Math.Abs(experiment.Y) <= 1))
            throw new InvalidOperationException("Параметры волнового пакета вне допустимого диапазона.");

        if (experiment != _experiment || settings.Step < Step)
        {
            _experiment = null;
            if (Size != experiment.Size || !experiment.UseGpu) Dispose();
            if (Size != experiment.Size) Resize(experiment.Size);
            if (experiment.UseGpu) _scratch = [];
            else if (_scratch.Length != Count) _scratch = new Complex[Count];
            Initialize(experiment, token);
            if (experiment.UseGpu)
            {
                _gpu ??= new SchrodingerGpuEngine(Size, _offDiagonal);
                _gpu.Upload(_wave, _halfPhase);
                _restoreGpuWave = false;
            }
            _experiment = experiment;
            Step = 0;
        }
        long start = Step;
        int previousProgress = 0;
        void Report(long done)
        {
            if (progress == null) return;
            int value = 6 + (int)(74.0 * done / (settings.Step - start));
            if (value == previousProgress) return;
            previousProgress = value;
            progress.Report(value);
        }
        if (_gpu != null && Step < settings.Step)
        {
            try
            {
                if (_restoreGpuWave) _gpu.UploadWave(_wave);
                _gpu.Advance(settings.Step - Step, _wave, token, Report);
                _restoreGpuWave = false;
                Step = settings.Step;
            }
            catch (OperationCanceledException)
            {
                // На ЦП сохранено поле последнего завершённого расчёта.
                _restoreGpuWave = true;
                throw;
            }
            catch
            {
                // Частично выполненная очередь ГП уже не соответствует снимку на ЦП.
                Dispose();
                throw;
            }
        }
        while (Step < settings.Step)
        {
            token.ThrowIfCancellationRequested();
            ApplyHalfPotential();
            PropagateAndTranspose(_wave, _scratch);
            PropagateAndTranspose(_scratch, _wave);
            ApplyHalfPotential();
            Step++;
            if ((Step - start) % 8 == 0) Report(Step - start);
        }
        token.ThrowIfCancellationRequested();
        Measure(token);
    }

    private void Initialize(Experiment p, CancellationToken token)
    {
        // При чётной ширине середина полосы лежит между соседними узлами.
        bool InStrip(double coordinate) => coordinate >= -p.Width / 2.0 && coordinate < p.Width / 2.0;
        var (sin, cos) = Math.SinCos(p.Angle * Math.PI / 180);
        double norm = 0;
        int i = 0;
        for (int row = 0; row < Size; row++)
        for (int col = 0; col < Size; col++, i++)
        {
            if (col == 0) token.ThrowIfCancellationRequested();
            double x = (col - Radius) * Spacing, y = (row - Radius) * Spacing;
            double dx = x - 72 * p.X, dy = y - 72 * p.Y;
            double amplitude = Math.Exp(-(dx * dx + dy * dy) / (4 * p.Sigma * p.Sigma));
            _wave[i] = Complex.FromPolarCoordinates(amplitude, p.K * (dx * cos + dy * sin));
            norm += amplitude * amplitude;
            double v = p.Height * (p.Shape switch
            {
                QuantumPotential.Barrier when InStrip(x) => 1,
                QuantumPotential.SingleSlit when Math.Abs(x) < 1.5 && !InStrip(y) => 1,
                QuantumPotential.DoubleSlit when Math.Abs(x) < 1.5 && !InStrip(Math.Abs(y) - 13) => 1,
                QuantumPotential.Disk when x * x + y * y <= p.Width * p.Width => 1,
                QuantumPotential.Oscillator => (x * x + y * y) / (72 * 72),
                _ => 0
            });
            _potential[i] = v;
            _halfPhase[i] = Complex.FromPolarCoordinates(1, -Dt * v / 2);
        }
        double scale = 1 / Math.Sqrt(norm);
        for (i = 0; i < Count; i++) _wave[i] *= scale;
    }

    private void ApplyHalfPotential()
    {
        for (int i = 0; i < Count; i++) _wave[i] *= _halfPhase[i];
    }

    private void PropagateAndTranspose(Complex[] source, Complex[] destination)
    {
        // Кранк — Николсон: решаем для полусуммы старого и нового поля.
        // За границами строки ψ = 0. После транспонирования второй проход идёт по Y.
        Span<Complex> row = stackalloc Complex[Size];
        for (int y = 0; y < Size; y++)
        {
            int offset = y * Size;
            Complex previous = default;
            for (int x = 0; x < Size; x++)
            {
                previous = (source[offset + x] - _offDiagonal * previous) * _inverse[x];
                row[x] = previous;
            }
            Complex next = default;
            for (int x = Size - 1; x >= 0; x--)
            {
                next = row[x] - _offDiagonal * _inverse[x] * next;
                destination[x * Size + y] = 2 * next - source[offset + x];
            }
        }
    }

    private void Measure(CancellationToken token)
    {
        double norm = 0, right = 0, mx = 0, my = 0, peak = 0;
        for (int i = 0; i < Count; i++)
        {
            if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
            double x = i % Size - Radius, y = i / Size - Radius;
            Complex z = _wave[i];
            double density = z.Real * z.Real + z.Imaginary * z.Imaginary;
            norm += density;
            if (x > 0) right += density;
            mx += x * density;
            my += y * density;
            peak = Math.Max(peak, density);
        }
        Probability = norm;
        RightProbability = right;
        MeanX = mx * Spacing / norm;
        MeanY = my * Spacing / norm;
        Peak = peak;
    }
}
