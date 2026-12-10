using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using WinFormsApp2.Forms;
namespace WinFormsApp2
{
    internal static class Program
    {
        /// <summary>
        ///  The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();
            ThemeManager.Initialize();
            Application.Run(new LoginForm());
        }
    }
}