using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace MotorolaGP
{
    public class RadioData
    {
        public string Model { get; set; }
        public string SerialNumber { get; set; }
        public List<double> Frequencies { get; set; } = new List<double>();
    }

    public static class Gp340Reader
    {
        // Автопоиск последнего USB COM-порта (аналог FindUsbComPort из VBA)
        public static string FindUsbComPort()
        {
            string foundPort = null;
            using (var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
            {
                foreach (ManagementObject obj in searcher.Get())
                {
                    string name = obj["Name"]?.ToString() ?? "";
                    var match = Regex.Match(name, @"\((COM\d+)\)");
                    if (match.Success)
                    {
                        foundPort = match.Groups[1].Value;
                    }
                }
            }
            return foundPort;
        }

        // Чтение данных из GP340 по протоколу SBEP
        public static RadioData ReadRadio(string portName = null)
        {
            if (string.IsNullOrEmpty(portName))
                portName = FindUsbComPort();

            if (string.IsNullOrEmpty(portName))
                throw new Exception("USB COM-порт программатора не найден.");

            using (var port = new SerialPort(portName, 9600, Parity.None, 8, StopBits.One))
            {
                port.ReadTimeout = 500;
                port.WriteTimeout = 500;
                port.Open();

                // Подача питания на RIB / USB-программатор
                port.DtrEnable = true;
                port.RtsEnable = true;
                Thread.Sleep(250); // Пауза на стабилизацию питания рации

                try
                {
                    // Читаем блок памяти codeplug (0x00010000 - 0x000107FF) с 4-байтовой адресацией
                    byte[] memoryDump = ReadMemoryBlock(port, 0x00010000, 0x0800);
                    return ParseGp340Dump(memoryDump);
                }
                finally
                {
                    // Снимаем питание с линий управления перед закрытием
                    port.DtrEnable = false;
                    port.RtsEnable = false;
                }
            }
        }

        private static byte[] ReadMemoryBlock(SerialPort port, uint startAddress, int totalLength)
        {
            List<byte> buffer = new List<byte>();
            const int chunkSize = 32; // Читаем блоками по 32 байта

            for (uint offset = 0; offset < totalLength; offset += chunkSize)
            {
                uint addr = startAddress + offset;
                byte[] cmd = BuildSbepReadCommand(addr, (byte)chunkSize);

                port.DiscardInBuffer();
                port.Write(cmd, 0, cmd.Length);

                // Ожидаем эхо-байты (если однопроводная шина BUS+) + заголовок + данные + CRC
                Thread.Sleep(40);
                int available = port.BytesToRead;
                if (available > 0)
                {
                    byte[] reply = new byte[available];
                    port.Read(reply, 0, available);

                    // Отсекаем эхо отправленной команды и служебные байты SBEP
                    int dataStart = cmd.Length + 3;
                    if (reply.Length > dataStart + chunkSize)
                    {
                        for (int i = 0; i < chunkSize; i++)
                            buffer.Add(reply[dataStart + i]);
                    }
                }
            }

            if (buffer.Count == 0)
                throw new Exception("Рация не отвечает. Проверьте подключение и питание.");

            return buffer.ToArray();
        }

        // Формирование пакета SBEP Read Data (0x11) с 4-байтовым адресом
        private static byte[] BuildSbepReadCommand(uint address, byte length)
        {
            // Код команды 0x11 (Read), длина адреса + данных = 5 байт
            byte[] packet = new byte[7];
            packet[0] = 0x11;
            packet[1] = 0x05;
            packet[2] = length;
            packet[3] = (byte)((address >> 24) & 0xFF);
            packet[4] = (byte)((address >> 16) & 0xFF);
            packet[5] = (byte)((address >> 8) & 0xFF);
            packet[6] = (byte)(address & 0xFF);

            // Расчет контрольной суммы (дополнение до 0xFF)
            int sum = 0;
            foreach (byte b in packet) sum += b;
            byte crc = (byte)(0xFF - (sum & 0xFF));

            byte[] fullPacket = new byte[8];
            Array.Copy(packet, fullPacket, 7);
            fullPacket[7] = crc;
            return fullPacket;
        }

        private static RadioData ParseGp340Dump(byte[] dump)
        {
            var data = new RadioData();
            string ascii = Encoding.ASCII.GetString(dump);

            // Поиск номера модели (например, MDH25KDC9AN3AE)
            var modelMatch = Regex.Match(ascii, @"MDH[0-9A-Z]{9,12}");
            data.Model = modelMatch.Success ? modelMatch.Value : "Не определена";

            // Поиск серийного номера (10 символов, обычно начинается с цифр/букв)
            var serialMatch = Regex.Match(ascii, @"\b\d{3}[A-Z]{2,3}\d{4,5}\b");
            data.SerialNumber = serialMatch.Success ? serialMatch.Value : "Не определен";

            // Извлечение частот VHF (шаг 5 кГц от базовой 103.000 МГц)
            for (int i = 0; i < dump.Length - 1; i += 2)
            {
                ushort raw = (ushort)((dump[i] << 8) | dump[i + 1]);
                double freq = 103.0 + (raw * 0.005);
                if (freq >= 136.0 && freq <= 174.0 && (raw % 5 == 0))
                {
                    if (!data.Frequencies.Contains(freq))
                        data.Frequencies.Add(Math.Round(freq, 4));
                }
            }

            return data;
        }

        // Тестовый метод без подключения физической рации
        public static RadioData ReadRadioMock()
        {
            return new RadioData
            {
                Model = "MDH25KDC9AN3AE",
                SerialNumber = "672TJU1234",
                Frequencies = new List<double> { 145.500, 145.625, 145.750, 148.200 }
            };
        }

    }


}
