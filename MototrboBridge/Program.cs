using System;
using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;

namespace MototrboBridge
{
    public class RadioData
    {
        public string Model { get; set; }
        public string SerialNumber { get; set; }
        public List<double> Frequencies { get; set; } = new List<double>();
    }

    class Program
    {
        static int Main(string[] args)
        {
            // Настраиваем вывод консоли в UTF-8 без BOM
            Console.OutputEncoding = new UTF8Encoding(false);

            string ipAddress = args.Length > 0 && !string.IsNullOrWhiteSpace(args[0])
                ? args[0].Trim()
                : "192.168.10.1";

            try
            {
                RadioData radio;

                // Если передан аргумент --mock, отдаем тестовые данные для проверки без рации
                if (ipAddress.Equals("--mock", StringComparison.OrdinalIgnoreCase))
                {
                    radio = ReadMototrboMock();
                }
                else
                {
                    radio = ReadMototrboReal(ipAddress);
                }

                var serializer = new JavaScriptSerializer();
                Console.WriteLine(serializer.Serialize(radio));
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        private static RadioData ReadMototrboMock()
        {
            return new RadioData
            {
                Model = "MDH02JDC9VA1AN (DP2400e)",
                SerialNumber = "446TRB9876",
                Frequencies = new List<double> { 433.075, 433.100, 446.00625, 446.09375 }
            };
        }

        private static RadioData ReadMototrboReal(string ipAddress)
        {
            // TODO: Сюда подставляются вызовы XNL / PBA из вашего рабочего PowerShell-скрипта
            // 1. Подключение по TCP к ipAddress:8002 (стандартный порт XNL/XCMP)
            // 2. Инициализация XNL-сессии и авторизация ключа
            // 3. Запрос ModelNumber, SerialNumber и чтение каналов через PBA/XCMP

            throw new NotImplementedException($"Подключение к {ipAddress} готово к вставке XNL/PBA логики.");
        }
    }
}
