using Microsoft.UI.Xaml.Controls;
using NyanDesk.Desktop.Services;

namespace NyanDesk.Desktop.Pages;

/// <summary>About page: build provenance, license and security notes.</summary>
public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        InitializeComponent();
        VersionValue.Text = AppInfo.Version;
        BuildValue.Text = AppInfo.InformationalVersion;
        CommitValue.Text = AppInfo.Commit;
        RuntimeValue.Text = $"{AppInfo.Runtime} · {AppInfo.Architecture}";
    }
}
