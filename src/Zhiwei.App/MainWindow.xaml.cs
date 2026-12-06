using Zhiwei.Core;

namespace Zhiwei.App;

public partial class MainWindow : System.Windows.Window
{
    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = $"v{AppInfo.Version} · .NET {Environment.Version} · {(Environment.Is64BitProcess ? "x64" : "x86")}";
    }
}
