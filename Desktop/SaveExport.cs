using Microsoft.Maui.ApplicationModel;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Workbench.WinUI;

public sealed class SaveExport : IExportBridge
{
    public Task<bool> OpenAsync(string path) => MainThread.InvokeOnMainThreadAsync(async () =>
        await global::Windows.System.Launcher.LaunchFileAsync(await StorageFile.GetFileFromPathAsync(path)));

    public Task<bool> SaveAsync(string fileName, byte[] content) =>
        MainThread.InvokeOnMainThreadAsync(async () =>
        {
            var extension = Path.GetExtension(fileName).ToLowerInvariant();
            var fileType = extension switch
            {
                ".csv" => "CSV document",
                ".xlsx" => "Excel workbook",
                "" => "File",
                _ => $"{extension[1..].ToUpperInvariant()} file"
            };

            var nativeWindow = Microsoft.Maui.Controls.Application.Current?.Windows
                .FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window
                ?? throw new InvalidOperationException("The workbench window is unavailable.");
            var picker = new FileSavePicker
            {
                SuggestedFileName = Path.GetFileNameWithoutExtension(fileName),
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                DefaultFileExtension = extension
            };
            picker.FileTypeChoices.Add(fileType, new List<string> { extension.Length > 0 ? extension : "." });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(nativeWindow));

            var file = await picker.PickSaveFileAsync();
            if (file is null)
                return false;

            await FileIO.WriteBytesAsync(file, content);
            return true;
        });
}

