using System;
using System.Windows.Forms;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Accelerometer
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Language language = null;
            try
            {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                string root = Configuration.FindRoot(args, "Accelerometer.ini");
                language = new Language(root);
                Application.Run(new MainForm(new Settings(root), language)); return 0;
            }
            catch (Exception error)
            {
                try { Console.Error.WriteLine(language == null ? error.ToString() : language.Error(error)); }
                catch (Exception) { Console.Error.WriteLine(error); }
                return 1;
            }
        }
    }
}
