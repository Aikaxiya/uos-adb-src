using System.Windows;

namespace UosAdb
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            // 必须在主窗口创建之前完成字体注入
            FontLoader.Initialize();
            base.OnStartup(e);
        }
    }
}
