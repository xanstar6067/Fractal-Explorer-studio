using System.Windows.Media;
using System.Windows.Media.Imaging;
using FractalExplorerWPF.Models;


namespace FractalExplorerWPF.Core.Rendering;

public static class LbmRenderer
{
    private static readonly int[] Diverging = Ramp([0x96fff4, 0x10bfdd, 0x185aaa, 0x0a1630, 0x9d2951, 0xff653b, 0xffeda1]);
    private static readonly int[] Sequential = Ramp([0x060e21, 0x273382, 0x006f9b, 0x06c3ae, 0xd3eb78, 0xff963a, 0xffede1]);

    private static int[] Ramp(int[] stops)
    {
        int[] ramp = new int[1025];
        for (int i = 0; i < ramp.Length; i++)
        {
            double x = i * (stops.Length - 1) / 1024.0;
            int k = Math.Min((int)x, stops.Length - 2);
            for (int shift = 0; shift <= 16; shift += 8)
            {
                int a = (stops[k] >> shift) & 255, b = (stops[k + 1] >> shift) & 255;
                ramp[i] |= (int)(a + (b - a) * (x - k)) << shift;
            }
        }
        return ramp;
    }

    public static void Draw(LbmSimulation sim, LbmView view, int[] pixels) => Draw(sim, view, pixels, sim.Width);

    internal static void Draw(LbmSimulation sim, LbmView view, int[] pixels, int width)
    {
        double scale = (double)sim.Width / width;
        for (int y = 0; y < width / 2; y++)
        for (int x = 0; x < width; x++)
        {
            int i = (int)((y + .5) * scale) * sim.Width + (int)((x + .5) * scale);
            int output = y * width + x;
            if (sim.Solid(i)) { pixels[output] = 0xf3f6ff; continue; }
            var (rho, u, v, dye) = sim.Read(i);
            float value = view switch
            {
                LbmView.Speed => MathF.Sqrt(u * u + v * v) / .18f,
                LbmView.Pressure => .5f + (rho - 1) * 25,
                LbmView.Dye => .5f + .5f * MathF.CopySign(MathF.Sqrt(Math.Abs(dye)), dye),
                _ => .5f + Curl(sim, i) * 50
            };
            pixels[output] = (view == LbmView.Speed ? Sequential : Diverging)[Math.Clamp((int)(value * 1024), 0, 1024)];
        }
    }

    private static float Curl(LbmSimulation sim, int i)
    {
        if (i % sim.Width == 0 || i % sim.Width == sim.Width - 1) return 0;
        return .5f * (sim.Read(i + 1).Y - sim.Read(i - 1).Y
            - sim.Read((i + sim.Width) % sim.Count).X + sim.Read((i + sim.Count - sim.Width) % sim.Count).X);
    }

    public static Task<BitmapSource> RenderAsync(LbmState state, int width, int height, CancellationToken token,
        IProgress<int>? progress = null) => Task.Run(() =>
            Render(new LbmSimulation(state), state.View, width, height, token, progress), token);

    public static Task<BitmapSource> PreviewAsync(int size, CancellationToken token) => Task.Run(() =>
    {
        var sim = new LbmSimulation(LbmScene.Pair, .09f);
        sim.Advance(200, .09f, .012f, token);
        return Render(sim, LbmView.Speed, size, size, token, crop: true);
    }, token);

    public static BitmapSource Render(LbmSimulation sim, LbmView view, int width, int height,
        CancellationToken token, IProgress<int>? progress = null, bool crop = false)
    {
        int[] field = new int[sim.Count], result = new int[checked(width * height)];
        Draw(sim, view, field);
        double scale = crop ? (double)height / sim.Height : Math.Min((double)width / sim.Width, (double)height / sim.Height);
        for (int y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            int row = (int)Math.Floor((y + .5 - height / 2.0) / scale + sim.Height / 2.0);
            for (int x = 0; x < width; x++)
            {
                int col = (int)Math.Floor((x + .5 - width / 2.0) / scale + (crop ? 74 : sim.Width / 2));
                result[y * width + x] = (uint)row < sim.Height && (uint)col < sim.Width ? field[row * sim.Width + col] : 0x080f20;
            }
            if ((y & 31) == 0) progress?.Report(100 * y / height);
        }
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, result, width * 4);
        image.Freeze();
        progress?.Report(100);
        return image;
    }
}
