using System;
using System.Windows.Forms;

namespace XplorerCheatEditorWinForms;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        UI.Theme.Load();
        Application.Run(new MainForm());
    }
}
