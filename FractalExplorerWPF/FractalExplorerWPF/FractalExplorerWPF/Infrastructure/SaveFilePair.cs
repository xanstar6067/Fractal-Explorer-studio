using System.IO;

namespace FractalExplorerWPF.Infrastructure;

internal static class SaveFilePair
{
    internal static void Publish(string temporaryPath, string path, bool replace)
    {
        if (!replace)
        {
            File.Move(temporaryPath, path, overwrite: false);
            return;
        }

        SendPreview(path);
        RecycleBin.ReplaceWith(temporaryPath, path);
    }

    internal static void Delete(string path)
    {
        SendPreview(path);
        RecycleBin.Send(path);
    }

    private static void SendPreview(string path)
    {
        // Если Корзина не принимает превью, JSON должен остаться доступным.
        // При последующем сбое JSON сохранится, а превью можно построить заново.
        string previewPath = Path.ChangeExtension(path, ".png");
        try { RecycleBin.Send(previewPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            throw new IOException($"Не удалось переместить превью в Корзину: {previewPath}{Environment.NewLine}{ex.Message}", ex);
        }
    }
}
