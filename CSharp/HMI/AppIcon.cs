using System.Drawing;

namespace SimHub2SimRig.HMI
{
    public static class AppIcon
    {
        public static readonly Icon Value = Load();

        static Icon Load()
        {
            using (var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("SimHub2SimRig.AppIcon.ico"))
            using (var icon = new Icon(stream, 256, 256))
                return (Icon)icon.Clone();
        }
    }
}
