using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using ExcelDna.Integration;
using ExcelDna.Integration.CustomUI;

namespace RadioAddIn.Icom
{
    [ComVisible(true)]
    public class icF3GRibbon : ExcelRibbon
    {
        public override string GetCustomUI(string RibbonID)
        {
            string ns = "http://schemas." + "microsoft.com" + "/office/2009/07/customui";
            return $@"<customUI xmlns='{ns}' xmlns:r='RadioToolsNamespace'>
              <ribbon>
                <tabs>
                  <tab idQ='r:TabRadioTools' label='Рации'>
                    <group id='grpIcomMain' label='ICOM'>
                      <menu id='menuIcomF3G' label='IC-F3G' size='large' imageMso='PhoneCall'>
                        <button id='btnReadIcomF3G' 
                                label='Считать' 
                                imageMso='ImportSharePointList' 
                                onAction='OnReadIcomClick' />
                        <button id='btnEditIcomSn' 
                                label='Изменить S/N' 
                                imageMso='Rename' 
                                onAction='OnEditIcomSerialClick' />
                      </menu>
                    </group>
                  </tab>
                </tabs>
              </ribbon>
            </customUI>";
        }

        public void OnReadIcomClick(IRibbonControl control)
        {
            ProcessIcomRadio(forceEditSerial: false);
        }

        public void OnEditIcomSerialClick(IRibbonControl control)
        {
            ProcessIcomRadio(forceEditSerial: true);
        }

        private void ProcessIcomRadio(bool forceEditSerial)
        {
            try
            {
                icF3GRadioResult radio = icF3GReader.ReadAndSyncSerial(null, forceEditSerial);

                // 1. Сохранение UTF-8 JSON без BOM в папку Exports рядом с .xll
                string xllDir = Path.GetDirectoryName(ExcelDnaUtil.XllPath);
                string exportDir = Path.Combine(xllDir, "Exports");
                Directory.CreateDirectory(exportDir);

                string fileTag = string.IsNullOrEmpty(radio.SerialNumber)
                    ? DateTime.Now.ToString("yyyyMMdd_HHmmss")
                    : radio.SerialNumber;

                string jsonPath = Path.Combine(exportDir, string.Format("ICOM_{0}.json", fileTag));
                File.WriteAllText(jsonPath, radio.ToJson(), new UTF8Encoding(false));

                // 2. Вставка результата в активную ячейку Excel
                dynamic app = ExcelDnaUtil.Application;
                dynamic sheet = app.ActiveSheet;
                dynamic cell = app.ActiveCell;
                if (cell != null && sheet != null)
                {
                    int row = cell.Row;
                    int col = cell.Column;

                    sheet.Cells[row, col].Value2 = radio.Model;
                    sheet.Cells[row, col + 1].Value2 = radio.SerialNumber;
                    sheet.Cells[row, col + 2].Value2 = string.Join(";", radio.Channels.Select(c => c.First().Value));
                }

                string title = forceEditSerial ? "S/N обновлён" : "ICOM IC-F3G";
                //MessageBox.Show(
                    //string.Format("Модель: {0}\nS/N: {1}\nКаналов: {2}", radio.Model, radio.SerialNumber, radio.Channels.Count),
                    //title,
                   // MessageBoxButtons.OK,
                   // MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Ошибка ICOM", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
