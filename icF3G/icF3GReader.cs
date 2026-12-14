using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace RadioAddIn.Icom
{
    public class icF3GRadioResult
    {
        public string Model { get; set; }
        public string SerialNumber { get; set; }
        public List<Dictionary<string, string>> Channels { get; set; }

        public icF3GRadioResult()
        {
            Channels = new List<Dictionary<string, string>>();
        }

        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine(string.Format("    \"Model\": \"{0}\",", EscapeJson(Model)));
            sb.AppendLine(string.Format("    \"SerialNumber\": \"{0}\",", EscapeJson(SerialNumber)));
            sb.AppendLine("    \"Channels\": [");

            for (int i = 0; i < Channels.Count; i++)
            {
                var kv = Channels[i].First();
                string comma = (i < Channels.Count - 1) ? "," : "";
                sb.AppendLine(string.Format("        {{ \"{0}\": \"{1}\" }}{2}", EscapeJson(kv.Key), EscapeJson(kv.Value), comma));
            }

            sb.AppendLine("    ]");
            sb.Append("}");
            return sb.ToString();
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }

    public static class icF3GReader
    {
        private static string _cachedPort = null;

        public static string FindIcomPort()
        {
            if (!string.IsNullOrEmpty(_cachedPort) && SerialPort.GetPortNames().Contains(_cachedPort))
                return _cachedPort;

            var netPorts = SerialPort.GetPortNames()
                .OrderBy(p =>
                {
                    int n;
                    string digits = new string(p.Where(char.IsDigit).ToArray());
                    return int.TryParse(digits, out n) ? n : 999;
                })
                .ToList();

            var ping = new List<byte> { 0xFE, 0xFE, 0xFD };

            foreach (string p in netPorts)
            {
                using (var tp = new SerialPort(p, 9600, Parity.None, 8, StopBits.One))
                {
                    tp.DtrEnable = true;
                    tp.RtsEnable = true;
                    tp.ReadTimeout = 100;
                    tp.WriteTimeout = 100;
                    try
                    {
                        tp.Open();
                        tp.DiscardInBuffer();
                        tp.Write(ping.ToArray(), 0, ping.Count);
                        Thread.Sleep(50);
                        if (tp.BytesToRead >= ping.Count)
                        {
                            _cachedPort = p;
                            return p;
                        }
                    }
                    catch
                    {
                    }
                }
            }

            throw new Exception("Программатор ICOM не обнаружен.");
        }

        public static icF3GRadioResult ReadAndSyncSerial(string portName = null, bool forceEditSerial = false)
        {
            if (string.IsNullOrWhiteSpace(portName))
                portName = FindIcomPort();

            var allBytes = new List<byte>();
            var modelList = new List<byte> { 0x22, 0x51, 0x02, 0x00 };

            using (var port = new SerialPort(portName, 9600, Parity.None, 8, StopBits.One))
            {
                port.DtrEnable = true;
                port.RtsEnable = true;
                port.ReadTimeout = 1000;
                port.Open();

                Thread.Sleep(80);
                port.DiscardInBuffer();

                var cmdE0 = new List<byte> { 0xFE, 0xFE, 0xEE, 0xEF, 0xE0, 0x00, 0x00, 0x00, 0x00, 0xFD };
                port.Write(cmdE0.ToArray(), 0, cmdE0.Count);
                Thread.Sleep(150);

                int initCount = port.BytesToRead;
                if (initCount > 0)
                {
                    var initBytes = new byte[initCount];
                    port.Read(initBytes, 0, initCount);
                    for (int i = 0; i < initBytes.Length - 8; i++)
                    {
                        if (initBytes[i] == 0xEF && initBytes[i + 1] == 0xEE && initBytes[i + 2] == 0xE1)
                        {
                            modelList = new List<byte> { initBytes[i + 3], initBytes[i + 4], initBytes[i + 5], initBytes[i + 6] };
                            break;
                        }
                    }
                }

                var cmdE2 = new List<byte> { 0xFE, 0xFE, 0xEE, 0xEF, 0xE2 };
                cmdE2.AddRange(modelList);
                cmdE2.Add(0xFD);
                port.Write(cmdE2.ToArray(), 0, cmdE2.Count);

                int idle = 0;
                while (idle < 4)
                {
                    if (port.BytesToRead > 0)
                    {
                        var buf = new byte[port.BytesToRead];
                        int read = port.Read(buf, 0, buf.Length);
                        for (int i = 0; i < read; i++) allBytes.Add(buf[i]);
                        idle = 0;
                    }
                    else
                    {
                        Thread.Sleep(50);
                        if (allBytes.Count > 100) idle++;
                        else if (++idle > 30) break;
                    }
                }

                if (allBytes.Count < 100)
                {
                    _cachedPort = null;
                    throw new Exception("Нет ответа от рации ICOM. Проверьте питание и кабель.");
                }

                var eeprom = Enumerable.Repeat((byte)0xFF, 4096).ToList();
                int maxAddr = 0;
                var pkt = new List<byte>();

                foreach (byte b in allBytes)
                {
                    if (b == 0xFE)
                    {
                        pkt.Clear();
                    }
                    else if (b == 0xFD)
                    {
                        if (pkt.Count >= 11 && pkt[0] == 0xEF && pkt[1] == 0xEE && pkt[2] == 0xE4)
                        {
                            string ascii = Encoding.ASCII.GetString(pkt.ToArray(), 3, pkt.Count - 5);
                            if (ascii.Length >= 6)
                            {
                                int addr = Convert.ToInt32(ascii.Substring(0, 4), 16);
                                int len = Convert.ToInt32(ascii.Substring(4, 2), 16);
                                for (int j = 0; j < len && (6 + j * 2 + 1) < ascii.Length; j++)
                                {
                                    eeprom[addr + j] = Convert.ToByte(ascii.Substring(6 + j * 2, 2), 16);
                                    if (addr + j > maxAddr) maxAddr = addr + j;
                                }
                            }
                        }
                        pkt.Clear();
                    }
                    else
                    {
                        pkt.Add(b);
                    }
                }

                string modelHex = string.Format("{0:X2} {1:X2} {2:X2} {3:X2}", modelList[0], modelList[1], modelList[2], modelList[3]);
                string modelName = MapModelName(modelHex);

                // Read Opening Text (0x0948..0x094E, 7 chars)
                string rawOpening = Encoding.ASCII.GetString(eeprom.Skip(0x0948).Take(7).ToArray()).Trim('\0', (char)0xFF, ' ');
                string serialNumber = (rawOpening.Length > 0 && rawOpening.All(char.IsDigit)) ? rawOpening : "";

                if (string.IsNullOrEmpty(serialNumber) || forceEditSerial)
                {
                    string entered = ShowSerialInputDialog(modelName, serialNumber);
                    if (!string.IsNullOrEmpty(entered) && entered != serialNumber && maxAddr >= 0x0BFF)
                    {
                        WriteOpeningTextExact(port, modelList, eeprom, entered);
                        serialNumber = entered;
                    }
                }

                var result = new icF3GRadioResult { Model = modelName, SerialNumber = serialNumber };

                for (int ch = 0; ch < 32; ch++)
                {
                    int chAddr = 0x0240 + (ch * 20);
                    if (eeprom[chAddr] == 0xFF) break;

                    double? rx = DecodeBcdFreq(eeprom, chAddr);
                    double? tx = DecodeBcdFreq(eeprom, chAddr + 3);
                    if (rx.HasValue)
                    {
                        double txVal = tx ?? rx.Value;
                        string txFreq = txVal.ToString("0.000", CultureInfo.InvariantCulture);
                        string rxFreq = rx.Value.ToString("0.000", CultureInfo.InvariantCulture);
                        string rxTone = DecodeTone(eeprom, chAddr + 6);
                        string txTone = DecodeTone(eeprom, chAddr + 8);

                        string txFull = string.IsNullOrEmpty(txTone) ? txFreq : string.Format("{0} ({1})", txFreq, txTone);
                        string rxFull = string.IsNullOrEmpty(rxTone) ? rxFreq : string.Format("{0} ({1})", rxFreq, rxTone);

                        var chDict = new Dictionary<string, string>();
                        chDict.Add((ch + 1).ToString(), (txFull == rxFull) ? rxFull : string.Format("{0}/{1}", txFull, rxFull));
                        result.Channels.Add(chDict);
                    }
                }

                return result;
            }
        }

        private static void WriteOpeningTextExact(SerialPort port, List<byte> modelList, List<byte> eeprom, string serial)
        {
            string padded = serial.PadRight(7, ' ');
            byte[] asciiBytes = Encoding.ASCII.GetBytes(padded);
            for (int k = 0; k < 7; k++) eeprom[0x0948 + k] = asciiBytes[k];
            eeprom[0x094F] = 0x00;
            eeprom[0x0093] = (byte)(eeprom[0x0093] | 0x20);

            port.DiscardInBuffer();

            var cmdE0 = new List<byte> { 0xFE, 0xFE, 0xEE, 0xEF, 0xE0, 0x00, 0x00, 0x00, 0x00, 0xFD };
            port.Write(cmdE0.ToArray(), 0, cmdE0.Count);
            Thread.Sleep(250);
            port.DiscardInBuffer();

            var cmdE3 = new List<byte> { 0xFE, 0xFE, 0xEE, 0xEF, 0xE3 };
            cmdE3.AddRange(modelList);
            cmdE3.Add(0xFD);
            port.Write(cmdE3.ToArray(), 0, cmdE3.Count);
            Thread.Sleep(225);

            for (int addr = 0x0070; addr <= 0x0BF0; addr += 16)
            {
                var sb = new StringBuilder();
                sb.AppendFormat("{0:X4}10", addr);
                int sum = ((addr >> 8) & 0xFF) + (addr & 0xFF) + 0x10;

                for (int j = 0; j < 16; j++)
                {
                    byte bVal = eeprom[addr + j];
                    sb.AppendFormat("{0:X2}", bVal);
                    sum += bVal;
                }

                int csum = (0x100 - (sum & 0xFF)) & 0xFF;
                sb.AppendFormat("{0:X2}", csum);

                var frame = new List<byte> { 0xFE, 0xFE, 0xEE, 0xEF, 0xE4 };
                frame.AddRange(Encoding.ASCII.GetBytes(sb.ToString()));
                frame.Add(0xFD);
                port.Write(frame.ToArray(), 0, frame.Count);
                Thread.Sleep(50);
            }

            var cmdE5 = new List<byte> { 0xFE, 0xFE, 0xEE, 0xEF, 0xE5, 0x49, 0x63, 0x6F, 0x6D, 0x20, 0x49, 0x6E, 0x63, 0x2E, 0xFD };
            port.DiscardInBuffer();
            port.Write(cmdE5.ToArray(), 0, cmdE5.Count);
            Thread.Sleep(400);

            int cnt = port.BytesToRead;
            if (cnt > 0)
            {
                var resp = new byte[cnt];
                port.Read(resp, 0, cnt);
                for (int i = cmdE5.Count; i <= resp.Length - 4; i++)
                {
                    if (resp[i] == 0xEF && resp[i + 1] == 0xEE && resp[i + 2] == 0xE6 && resp[i + 3] == 0x00)
                        return;
                }
            }

            throw new Exception("Рация не подтвердила завершение записи (E6 00).");
        }

        private static string DecodeTone(List<byte> b, int offset)
        {
            byte t0 = b[offset];
            byte t1 = b[offset + 1];

            if ((t0 == 0x00 && t1 == 0x00) || (t0 == 0xFF && t1 == 0xFF))
                return "";

            if ((t0 & 0x80) != 0)
            {
                int code = ((t0 & 0x07) * 100) + (((t1 >> 4) & 0x07) * 10) + (t1 & 0x07);
                return (code >= 23 && code <= 754)
                    ? string.Format("D{0:000}{1}", code, (t0 & 0x40) != 0 ? "I" : "N")
                    : "";
            }

            string hex = string.Format("{0:X2}{1:X2}", t0, t1);
            int tenths;
            return (int.TryParse(hex, out tenths) && tenths >= 670 && tenths <= 2541)
                ? (tenths / 10.0).ToString("0.0", CultureInfo.InvariantCulture)
                : "";
        }

        private static string MapModelName(string hex)
        {
            switch (hex)
            {
                case "22 51 02 00": return "ic-F3GS";
                case "22 51 02 01": return "ic-F3GS-2";
                case "22 51 01 00": return "ic-F3GT";
                case "22 51 01 01": return "ic-F3GT-2";
                case "22 52 02 00": return "ic-F4GS";
                case "22 52 01 00": return "ic-F4GT";
                default: return "ic-F3G (" + hex + ")";
            }
        }

        private static double? DecodeBcdFreq(List<byte> b, int offset)
        {
            byte b0 = b[offset];
            byte b1 = b[offset + 1];
            byte b2 = b[offset + 2];

            if (b0 == 0x00 || b0 == 0xFF) return null;

            string hex = string.Format("{0:X2}{1:X2}{2:X2}", b0, b1, b2);
            int digits;
            if (!int.TryParse(hex, out digits)) return null;

            double freq = digits / 1000.0;
            return (freq >= 136.0 && freq <= 174.0) ? (double?)freq : null;
        }

        private static string ShowSerialInputDialog(string title, string currentSerial = "")
        {
            using (var form = new Form
            {
                Text = title,
                Size = new Size(350, 170),
                StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                TopMost = true
            })
            {
                var lbl = new System.Windows.Forms.Label
                {
                    Location = new Point(15, 15),
                    Size = new Size(310, 20),
                    Text = "Введите серийный номер (до 7 цифр):"
                };

                var tb = new TextBox
                {
                    Location = new Point(15, 42),
                    Size = new Size(305, 25),
                    Font = new Font("Segoe UI", 11f),
                    MaxLength = 7,
                    Text = currentSerial ?? ""
                };

                tb.KeyPress += (s, e) =>
                {
                    if (!char.IsDigit(e.KeyChar) && e.KeyChar != (char)Keys.Back)
                        e.Handled = true;
                };

                tb.TextChanged += (s, e) =>
                {
                    string c = new string(tb.Text.Where(char.IsDigit).ToArray());
                    if (tb.Text != c)
                    {
                        tb.Text = c;
                        tb.SelectionStart = c.Length;
                    }
                };

                var ok = new Button
                {
                    Location = new Point(150, 84),
                    Size = new Size(85, 28),
                    Text = "Записать",
                    DialogResult = DialogResult.OK
                };

                var cancel = new Button
                {
                    Location = new Point(245, 84),
                    Size = new Size(75, 28),
                    Text = "Отмена",
                    DialogResult = DialogResult.Cancel
                };

                form.Controls.Add(lbl);
                form.Controls.Add(tb);
                form.Controls.Add(ok);
                form.Controls.Add(cancel);
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                form.Shown += (s, e) => { tb.Focus(); tb.SelectAll(); };

                return form.ShowDialog() == DialogResult.OK ? tb.Text.Trim() : "";
            }
        }
    }
}