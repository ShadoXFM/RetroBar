using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Utilities
{
    /// <summary>The name and the icon of a drive as File Explorer shows them ("SSD (C:)" and the drive's own icon), asked of the shell.</summary>
    public static class DriveShell
    {
        public static (string Name, ImageSource Icon) Get(string letter)
        {
            string root = letter.TrimEnd('\\') + "\\";
            var info = new ShFileInfo();
            // The large icon (32 pixels), shown smaller: sharper at the scales above 100% than the small one stretched.
            IntPtr result = SHGetFileInfo(root, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiDisplayName | ShgfiIcon | ShgfiLargeIcon);
            string name = result != IntPtr.Zero && !string.IsNullOrEmpty(info.DisplayName) ? info.DisplayName : letter;
            ImageSource icon = null;
            if (result != IntPtr.Zero && info.Icon != IntPtr.Zero)
            {
                try
                {
                    BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                    icon = source;
                }
                finally
                {
                    DestroyIcon(info.Icon);
                }
            }

            return (name, icon);
        }

        private const uint ShgfiIcon = 0x100;
        private const uint ShgfiDisplayName = 0x200;
        private const uint ShgfiLargeIcon = 0x0;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShFileInfo
        {
            public IntPtr Icon;
            public int IconIndex;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string TypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);
    }
}
