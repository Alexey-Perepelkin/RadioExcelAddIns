using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ExcelDna.Integration;
using ExcelDna.Integration.CustomUI;

namespace MotorolaGP
{
    public class RadioExportModel
    {
        public string Brand { get; set; } = "Motorola GP";
        public string Model { get; set; }
        public string SerialNumber { get; set; }
        public string Frequencies { get; set; }
        public string UpdatedAt { get; set; }
    }

    [ComVisible(true)]
    public class GpRibbon : ExcelRibbon
    {
        public override string GetCustomUI(string RibbonID)
        {
            string ns = "http://schemas." + "microsoft.com" + "/office/2009/07/customui";
            return $@"<customUI xmlns='{ns}' xmlns:r='RadioToolsNamespace'>
              <ribbon>
                <tabs>
                  <tab idQ='r:TabRadioTools' label='Рации'>
                    <group id='GroupMotorolaGP' label='Motorola GP'>
                      <button id='BtnReadGP' 
                              label='Считать GP' 
                              size='large' 
                              imageMso='ImportSharePointList' 
                              onAction='OnReadGpClick' />
                    </group>
                  </tab>
                </tabs>
              </ribbon>
            </customUI>";
        }

        public void OnReadGpClick(IRibbonControl control)
        {
            try
            {
                dynamic xlApp = ExcelDnaUtil.Application;

                // 1. Выбор порта и прямое чтение рации без создания временных файлов
                string portName = Gp340Standalone.SelectComPort();
                if (string.IsNullOrEmpty(portName))
                    return;

                string rawResult = Gp340Standalone.ReadRadio(portName);
                if (string.IsNullOrWhiteSpace(rawResult))
                {
                    MessageBox.Show("Пустой ответ от рации.", "Motorola GP", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // 2. Разделяем строку по ';': [0]=Модель, [1]=Серийник, [2..]=Все частоты с PL
                string[] parts = rawResult.Split(';');
                string model = parts.Length > 0 ? parts[0].Trim() : "GP340";
                string serial = parts.Length > 1 ? parts[1].Trim() : "Unknown";
                string frequencies = parts.Length > 2 ? string.Join(";", parts.Skip(2)) : "";

                // 3. Сохраняем/перезаписываем JSON прямо в папку с XLL по серийному номеру
                var exportData = new RadioExportModel
                {
                    Model = model,
                    SerialNumber = serial,
                    Frequencies = frequencies,
                    UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                };

                string jsonContent = new JavaScriptSerializer().Serialize(exportData);
                string addInFolder = Path.GetDirectoryName(ExcelDnaUtil.XllPath);
                string exportDir = Path.Combine(addInFolder, "Exports");
                Directory.CreateDirectory(exportDir);

                string serialTag = string.IsNullOrEmpty(serial) ? "Unknown" : serial;
                string safeFileName = string.Join("_", serialTag.Split(Path.GetInvalidFileNameChars()));
                string fullJsonPath = Path.Combine(exportDir, string.Format("{0}.json", safeFileName));

                File.WriteAllText(fullJsonPath, jsonContent, new UTF8Encoding(false));


                // 4. Записываем в 3 ячейки вправо от выделенной (как текст через апостроф ')
                dynamic startCell = xlApp.ActiveCell;
                if (startCell != null)
                {
                    startCell.Value2 = "'" + model;               // 1-я ячейка: Код модели
                    startCell.Offset[0, 1].Value2 = "'" + serial; // 2-я правее: Серийный номер
                    startCell.Offset[0, 2].Value2 = "'" + frequencies; // 3-я правее: Все частоты с PL
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка Motorola GP:\n" + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}