using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace TrueStory
{
    public class Utils
    {
        public static bool IsValidFileName(string text)
        {
            if (text.Length == 0) { return false; }

            char[] invalid = Path.GetInvalidFileNameChars();
            bool valid = true;
            int i = 0;
            while (valid && i < invalid.Length)
            {
                valid = valid && !text.Contains(invalid[i]);

                if (valid) { i++; }
            }

            return valid;
        }

        public static bool IsValidFolderName(string text)
        {
            if (text.Length == 0) { return false; }

            char[] invalid = Path.GetInvalidPathChars();
            bool valid = true;
            int i = 0;
            while (valid && i < invalid.Length)
            {
                valid = valid && !text.Contains(invalid[i]);

                if (valid) { i++; }
            }

            return valid;
        }

        public static string? GetExtension(string fileName)
        {
            string? result = Path.GetExtension(fileName);

            if (result != null)
            {
                if (result.Length > 0)
                {
                    result = result.Substring(1);
                }
            }

            return result;
        }

        public static bool HasAllowedExtension(string fileName, string[] allowedExtensions)
        {
            string ext = Path.GetExtension(fileName);

            bool allowed = false;

            if (ext.Length > 0)
            {
                int i = 0;
                while (!allowed && i < allowedExtensions.Length)
                {
                    if (ext.Substring(1).ToLower() == allowedExtensions[i]) { allowed = true; }
                    else { i++; }
                }
            }

            return allowed;
        }

        public static void ReadAllBytes(Stream stream, byte[] bytes)
        {
            if (bytes.Length == 0) { return; }

            int readed = 0;
            int readedTotal = 0;

            do
            {
                readed = stream.Read(bytes, readedTotal, bytes.Length - readedTotal);

                if (readed == 0) { throw new InvalidOperationException(); }
                else { readedTotal += readed; }
            }
            while (readedTotal < bytes.Length);

        }

        public static void ReadAllBytes(BinaryReader reader, byte[] bytes)
        {
            if (bytes.Length == 0) { return; }

            int readed = 0;
            int readedTotal = 0;

            do
            {
                readed = reader.Read(bytes, readedTotal, bytes.Length - readedTotal);

                if (readed == 0) { throw new InvalidOperationException(); }
                else { readedTotal += readed; }
            }
            while (readedTotal < bytes.Length);

        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();

        public static bool IsConsoleAvailable()
        {
            return (GetConsoleWindow() != IntPtr.Zero);
        }

        public static void Log(string message)
        {
            if (IsConsoleAvailable())
            {
                Console.WriteLine(message);
            }
        }

        public static void ClearLog()
        {
            if (IsConsoleAvailable())
            {
                Console.Clear();
            }
        }

        public static DependencyObject? FindChildRecursively(DependencyObject o, Predicate<DependencyObject> criteria)
        {
            DependencyObject? result = null;
            int i = 0;

            while(i < VisualTreeHelper.GetChildrenCount(o) && result == null)
            {
                DependencyObject? child = VisualTreeHelper.GetChild(o, i);

                if (child != null)
                {   if (criteria.Invoke(child)) { result = child; }
                    else { result = FindChildRecursively(child, criteria); }
                }

                if(result == null) { i++; }
            }

            return result;
        }

        public static bool Clip(double clipLeft, double clipTop, double clipRight, double clipBottom, ref double x, ref double y, ref double w, ref double h)
        {

            if (y < clipTop)
            {
                double overflowTop = clipTop - y;
                y += overflowTop;
                h -= overflowTop;
            }

            if (y + h > clipBottom)
            {
                double overflowBottom = (y + h) - clipBottom;
                h -= overflowBottom;
            }

            if (x < clipLeft)
            {
                double overflowLeft = clipLeft - x;
                x += overflowLeft;
                w -= overflowLeft;
            }

            if (x + w > clipRight)
            {
                double overflowRight = (x + w) - clipRight;
                w -= overflowRight;
            }

            return (w > 0 && h > 0);

        }

    }
}