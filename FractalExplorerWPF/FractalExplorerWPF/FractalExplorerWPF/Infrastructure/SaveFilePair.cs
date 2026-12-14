using System.IO;
using System.Text.Json.Nodes;
using FractalExplorerWPF.Infrastructure.Migrations;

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

        // The file may have changed since the manager loaded its list.
        EnsureCanReplace(path);
        SendPreview(path);
        RecycleBin.ReplaceWith(temporaryPath, path);
    }

    private static void EnsureCanReplace(string path)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is JsonObject save && SaveFormat.ReadVersion(save) > SaveFormat.CurrentVersion)
                throw new NewerSaveFormatException();
        }
        catch (FileNotFoundException)
        {
            // The original was removed after the save list was loaded.
        }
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

internal sealed class NewerSaveFormatException() : InvalidOperationException(NewerSaveFormatException.SaveAsMessage)
{
    internal const string SaveAsMessage = "Сохранение создано более новой версией программы. Сохраните изменения под другим именем.";
}
