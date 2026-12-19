using System;
using System.Windows.Forms;

namespace GptDegradeCheck
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Theme.InitDpi();
            Application.Run(new MainForm());
        }
    }
}
