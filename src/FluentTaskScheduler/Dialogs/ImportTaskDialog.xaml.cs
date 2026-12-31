using FluentTaskScheduler.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace FluentTaskScheduler.Dialogs;

/// <summary>Asks where an exported task goes and who it runs as, and imports it.</summary>
public sealed partial class ImportTaskDialog : ContentDialog
{
    public ImportTaskDialog(ImportTaskViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public ImportTaskViewModel ViewModel { get; }

    private async void Import_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // The dialog stays open until the task is really registered.
        ContentDialogButtonClickDeferral deferral = args.GetDeferral();
        try
        {
            args.Cancel = !await ViewModel.ImportAsync();
            // What is in the way shows at the top, which can be out of sight.
            if (args.Cancel) ImportScroller.ChangeView(null, 0, null);
        }
        finally
        {
            deferral.Complete();
        }
    }
}
