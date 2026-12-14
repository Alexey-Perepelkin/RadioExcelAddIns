using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace MotorolaGP
{
    public static class Gp340Standalone
    {
        public static string SelectComPort()
        {
            string[] portNames = SerialPort.GetPortNames().OrderBy(p => p).ToArray();
            if (portNames.Length == 0) throw new Exception("COM-порты не найдены");
            if (portNames.Length == 1) return portNames[0];

            var wmiPorts = new Dictionary<string, string>();
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string name = obj["Name"] != null ? obj["Name"].ToString() : "";
                        var m = Regex.Match(name, @"\((COM\d+)\)");
                        if (m.Success) wmiPorts[m.Groups[1].Value] = name;
                    }
                }
            }
            catch { }

            Application.EnableVisualStyles();
            using (var form = new Form())
            {
                form.Text = "Выберите COM-порт (Motorola GP340)";
                form.Size = new Size(420, 165);
                form.StartPosition = FormStartPosition.CenterScreen;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.MaximizeBox = false;
                form.MinimizeBox = false;
                form.TopMost = true;

                var combo = new ComboBox
                {
                    Location = new Point(15, 25),
                    Size = new Size(375, 25),
                    DropDownStyle = ComboBoxStyle.DropDownList
                };

                foreach (string p in portNames)
                    combo.Items.Add(wmiPorts.ContainsKey(p) ? wmiPorts[p] : p);

                combo.SelectedIndex = combo.Items.Count - 1;
                form.Controls.Add(combo);

                var btnOk = new Button
                {
                    Text = "Считать",
                    Location = new Point(280, 75),
                    Size = new Size(110, 30),
                    DialogResult = DialogResult.OK
                };
                form.AcceptButton = btnOk;
                form.Controls.Add(btnOk);

                if (form.ShowDialog() == DialogResult.OK && combo.SelectedItem != null)
                {
                    string sel = combo.SelectedItem.ToString();
                    var m = Regex.Match(sel, @"\((COM\d+)\)");
                    return m.Success ? m.Groups[1].Value : sel;
                }
            }
            return null;
        }

        public static string ReadRadio(string portName)
        {
            var radio = new Gp340Final(portName);
            try
            {
                radio.Open();
                radio.InitSession();

                byte[] id1 = radio.ReadExtBlock(0x0180, 0x40);
                byte[] id2 = radio.ReadExtBlock(0x01C0, 0x40);
                if (id1 == null || id2 == null) throw new Exception("Нет ответа от GP340 на порту " + portName);

                byte[] idBuf = new byte[128];
                Array.Copy(id1, 0, idBuf, 0, 64);
                Array.Copy(id2, 0, idBuf, 64, 64);

                string serial = Encoding.ASCII.GetString(idBuf, 0x0E, 10).Trim('\0', ' ');
                string model = Encoding.ASCII.GetString(idBuf, 0x18, 10).Trim('\0', ' ');
                if (string.IsNullOrEmpty(model)) model = "GP340";
                if (string.IsNullOrEmpty(serial)) serial = "Unknown";

                var chList = new List<byte>();
                foreach (ushort addr in new ushort[] { 0x0440, 0x0480, 0x04C0, 0x0500 })
                {
                    byte[] blk = radio.ReadExtBlock(addr, 0x40);
                    if (blk == null) throw new Exception("Сбой чтения блока 0x" + addr.ToString("X4"));
                    chList.AddRange(blk);
                }
                byte[] cBuf = chList.ToArray();

                var parts = new List<string> { model, serial };

                for (int ch = 0; ch < 16; ch++)
                {
                    int pos = 0x0B + (ch * 15);
                    if (pos - 1 >= cBuf.Length) break;

                    ushort txRaw = (ushort)(((cBuf[pos] & 0x3F) << 8) | cBuf[pos + 1]);
                    ushort rxRaw = (ushort)(((cBuf[pos + 2] & 0x3F) << 8) | cBuf[pos + 3]);

                    if (txRaw < 6000 && rxRaw >= 6000) txRaw = rxRaw;

                    if (txRaw >= 6000 && txRaw <= 15000 && rxRaw >= 6000 && rxRaw <= 15000)
                    {
                        double txMhz = 103.0 + (txRaw * 0.005);
                        double rxMhz = 103.0 + (rxRaw * 0.005);

                        string txPl = ParsePlWord((ushort)((cBuf[pos - 4] << 8) | cBuf[pos - 3]));
                        string rxPl = ParsePlWord((ushort)((cBuf[pos - 2] << 8) | cBuf[pos - 1]));

                        string txStr = txMhz.ToString("0.000", CultureInfo.InvariantCulture) + txPl;
                        string rxStr = rxMhz.ToString("0.000", CultureInfo.InvariantCulture) + rxPl;

                        parts.Add(txStr == rxStr ? txStr : (txStr + "/" + rxStr));
                    }
                }

                return string.Join(";", parts);
            }
            finally
            {
                radio.Close();
            }
        }

        private static string ParsePlWord(ushort word)
        {
            int tenths = word & 0x0FFF;
            if ((word & 0xF000) != 0 && tenths >= 600 && tenths <= 2600)
            {
                return "(" + (tenths / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + ")";
            }
            return "";
        }
    }

    public class Gp340Final
    {
        private SafeFileHandle _hPort;
        private string _portName;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetCommState(SafeFileHandle hFile, ref DCB lpDCB);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetCommState(SafeFileHandle hFile, ref DCB lpDCB);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetCommTimeouts(SafeFileHandle hFile, ref COMMTIMEOUTS lpCommTimeouts);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool EscapeCommFunction(SafeFileHandle hFile, uint dwFunc);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool PurgeComm(SafeFileHandle hFile, uint dwFlags);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(SafeFileHandle hFile, byte[] lpBuffer, uint nNumberOfBytesToWrite, out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(SafeFileHandle hFile, byte[] lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, IntPtr lpOverlapped);

        [StructLayout(LayoutKind.Sequential)]
        private struct DCB
        {
            public uint DCBlength; public uint BaudRate; public uint Flags; public ushort wReserved;
            public ushort XonLim; public ushort XoffLim; public byte ByteSize; public byte Parity;
            public byte StopBits; public byte XonChar; public byte XoffChar; public byte ErrorChar;
            public byte EofChar; public byte EvtChar; public ushort wReserved1;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct COMMTIMEOUTS
        {
            public uint ReadIntervalTimeout; public uint ReadTotalTimeoutMultiplier; public uint ReadTotalTimeoutConstant;
            public uint WriteTotalTimeoutMultiplier; public uint WriteTotalTimeoutConstant;
        }

        public Gp340Final(string portName) { _portName = portName; }

        public void Open()
        {
            _hPort = CreateFile("\\\\.\\" + _portName, 0xC0000000, 0, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (_hPort.IsInvalid) throw new Exception("Не удалось открыть порт " + _portName);
            DCB dcb = new DCB(); dcb.DCBlength = (uint)Marshal.SizeOf(typeof(DCB));
            GetCommState(_hPort, ref dcb);
            dcb.BaudRate = 9600; dcb.ByteSize = 8; dcb.Parity = 0; dcb.StopBits = 0;
            SetCommState(_hPort, ref dcb);
            COMMTIMEOUTS t = new COMMTIMEOUTS { ReadIntervalTimeout = 20, ReadTotalTimeoutMultiplier = 2, ReadTotalTimeoutConstant = 100 };
            SetCommTimeouts(_hPort, ref t);
            EscapeCommFunction(_hPort, 5); EscapeCommFunction(_hPort, 4);
            Thread.Sleep(120);
        }

        public void Close()
        {
            if (_hPort != null && !_hPort.IsClosed)
            {
                EscapeCommFunction(_hPort, 6); EscapeCommFunction(_hPort, 4);
                _hPort.Close();
            }
        }

        public void SendAck()
        {
            uint w;
            WriteFile(_hPort, new byte[] { 0x50 }, 1, out w, IntPtr.Zero);
            Thread.Sleep(12);
            ReadRaw(16);
        }

        public byte[] SendFrame(byte[] body, int waitMs)
        {
            PurgeComm(_hPort, 0x000C);
            int sum = 0;
            foreach (byte b in body) sum += b;
            byte cs = (byte)((0xFF - (sum & 0xFF)) & 0xFF);
            byte[] req = new byte[body.Length + 1];
            Array.Copy(body, req, body.Length);
            req[req.Length - 1] = cs;
            uint w; WriteFile(_hPort, req, (uint)req.Length, out w, IntPtr.Zero);
            Thread.Sleep(waitMs);
            byte[] raw = ReadRaw(300);
            if (raw != null && raw.Length >= req.Length)
            {
                bool match = true;
                for (int i = 0; i < req.Length; i++)
                {
                    if (raw[i] != req[i]) { match = false; break; }
                }
                if (match)
                {
                    byte[] clean = new byte[raw.Length - req.Length];
                    Array.Copy(raw, req.Length, clean, 0, clean.Length);
                    return clean;
                }
            }
            return raw;
        }
        public void InitSession()
        {
            PurgeComm(_hPort, 0x000C);
            EscapeCommFunction(_hPort, 8); Thread.Sleep(55);
            EscapeCommFunction(_hPort, 9); Thread.Sleep(15);
            byte[] wake = new byte[] { 0x00, 0x12, 0x01, 0x06, 0x02 };
            uint w; WriteFile(_hPort, wake, 5, out w, IntPtr.Zero);
            Thread.Sleep(50);
            ReadRaw(32);
            foreach (byte sub in new byte[] { 0x00, 0x01, 0x02 })
            {
                byte[] r = SendFrame(new byte[] { 0xF2, 0x11, sub }, 70);
                if (r != null && r.Length > 1 && r[0] == 0x50) SendAck();
            }
        }
        public byte[] ReadExtBlock(ushort offset, byte length)
        {
            byte a2 = (byte)(0x01 + ((offset >> 8) & 0xFF));
            byte a1 = (byte)(offset & 0xFF);
            int waitMs = 60 + (int)(length * 1.2);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                byte[] resp = SendFrame(new byte[] { 0xF6, 0x11, length, 0x00, a2, a1, 0x00 }, waitMs);
                if (resp != null && resp.Length >= (9 + length) && resp[0] == 0x50 && resp[2] == 0x80)
                {
                    SendAck();
                    byte[] data = new byte[length];
                    Array.Copy(resp, 9, data, 0, length);
                    return data;
                }
                Thread.Sleep(30);
            }
            return null;
        }
        private byte[] ReadRaw(int maxLen)
        {
            byte[] buf = new byte[maxLen]; uint r;
            if (ReadFile(_hPort, buf, (uint)maxLen, out r, IntPtr.Zero) && r > 0)
            {
                byte[] res = new byte[r]; Array.Copy(buf, res, (int)r); return res;
            }
            return null;
        }
    }
}