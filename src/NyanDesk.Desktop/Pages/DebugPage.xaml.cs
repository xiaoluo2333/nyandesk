using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NyanDesk.Desktop.Services;
using NyanDesk.Ipc;
using Windows.ApplicationModel.DataTransfer;

namespace NyanDesk.Desktop.Pages;

/// <summary>Debug page, available only with <c>--debug</c>. No credentials are shown.</summary>
public sealed partial class DebugPage : Page
{
    public DebugPage()
    {
        InitializeComponent();
        PipeValue.Text = IpcConstants.ServicePipeName;
    }

    private void OnCopyDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        var builder = new StringBuilder();
        builder.AppendLine("NyanDesk diagnostics");
        builder.AppendLine("version=" + AppInfo.Version);
        builder.AppendLine("informationalVersion=" + AppInfo.InformationalVersion);
        builder.AppendLine("commit=" + AppInfo.Commit);
        builder.AppendLine("runtime=" + AppInfo.Runtime);
        builder.AppendLine("architecture=" + AppInfo.Architecture);
        builder.AppendLine("pipe=" + IpcConstants.ServicePipeName);
        builder.AppendLine("serviceStatus=" + App.State.ServiceStatus);
        builder.AppendLine("debug=true");

        var package = new DataPackage();
        package.SetText(builder.ToString());
        Clipboard.SetContent(package);
        Clipboard.Flush();

        CopyFeedback.Text = Strings.Get("Debug_Copied");
        CopyFeedback.Visibility = Visibility.Visible;
    }
}
