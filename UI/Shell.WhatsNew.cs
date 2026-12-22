using MudBlazor;

namespace Workbench;

public partial class Shell
{


    /// <summary>Once after the version changes. First run only records the version: a new user has no "before" to compare with.</summary>
    private async Task ShowWhatsNewIfUpdated()
    {
        try
        {
            var unseen = new WhatsNewStore().TakeUnseen(Version.Current.Version);
            if (unseen.Count == 0) return;
            await Dialogs.ShowAsync<WhatsNewDialog>("What's new",
                new DialogParameters<WhatsNewDialog> { { x => x.Versions, unseen } },
                new DialogOptions { MaxWidth = MaxWidth.ExtraSmall, FullWidth = true, CloseButton = true, CloseOnEscapeKey = true });
        }
        catch (Exception) { }
    }
}
