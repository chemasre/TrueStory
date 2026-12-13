using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;

namespace TrueStory
{
    public partial class FileEditor
    {

        public static int UtilsFindFirstNonSpace(string line)
        {
            int firstNonSpace = -1;
            int j = 0;
            while (j < line.Length && firstNonSpace < 0)
            {
                if (line.ElementAt(j) != ' ') { firstNonSpace = j; }
                else { j++; }
            }

            if (firstNonSpace < 0) { firstNonSpace = line.Length; }

            return firstNonSpace;

        }

        public static int UtilsFindLastTabEquivalent(string lineText)
        {
            int i = 0;
            bool found = false;
            int lastTabEquivalent = -1;

            while (i < lineText.Length && !found)
            {
                int j = 0;
                bool isTabEquivalent = false;
                while (j < Constants.tabEquivalents.Length && !isTabEquivalent)
                {
                    if (lineText[i] == Constants.tabEquivalents[j]) { isTabEquivalent = true; }
                    else { j++; }
                }

                if (!isTabEquivalent) { found = true; lastTabEquivalent = i; }
                else
                {
                    i++;
                }
            }

            return lastTabEquivalent;
        }


        /**********************************************************************************************************/
        /*   Uses code from https://dev.to/tkouba/mapping-windows-virtual-keys-to-actual-characters-in-net-3n3a   */
        /**********************************************************************************************************/

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKeyEx(uint uCode, uint uMapType, IntPtr dwhkl);

        [DllImport("user32.dll", EntryPoint = "ToUnicodeEx")]
        private static extern int ToUnicodeExPtr(
            uint wVirtKey, uint wScanCode,
            byte[] lpKeyState,
            IntPtr pwszBuff,
            int cchBuff, uint wFlags,
            IntPtr dwhkl);

        private static string? VirtualKeyToString(int virtualKey)
        {
            // Build keyboard state explicitly
            var keyState = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                short state = GetKeyState(i);
                keyState[i] = (byte)(state < 0 ? 0x80 : 0);
            }

            // Resolve keyboard layout explicitly
            IntPtr hwnd = GetForegroundWindow();
            uint threadId = GetWindowThreadProcessId(hwnd, IntPtr.Zero);
            IntPtr layout = GetKeyboardLayout(threadId);
            uint scanCode = MapVirtualKeyEx((uint)virtualKey, 0, layout);

            IntPtr buffer = Marshal.AllocHGlobal(32); // The final trick
            try
            {
                int result = ToUnicodeExPtr((uint)virtualKey, scanCode, keyState, buffer, 8, 0, layout);
                return result > 0 ? Marshal.PtrToStringUni(buffer, result) : null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public static string? UtilsKeyEventToString(KeyEventArgs e)
        {
            string? result = null;

            int virtualKey = KeyInterop.VirtualKeyFromKey(e.Key);
            if (virtualKey >= 0)
            {
                result = VirtualKeyToString(virtualKey);
            }

            return result;
        }
    }
}
