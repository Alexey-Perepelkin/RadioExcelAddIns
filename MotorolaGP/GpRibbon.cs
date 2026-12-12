using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ExcelDna.Integration;
using ExcelDna.Integration.CustomUI;

namespace MotorolaGP
{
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

                // 1. Читаем рацию (для теста без рации можно временно закомментировать ReadRadio)
               
                // RadioData radio = Gp340Reader.ReadRadio();

                //======Test=================
                RadioData radio = Gp340Reader.ReadRadioMock();

                // 2. Сериализуем объект в чистый JSON
                var serializer = new JavaScriptSerializer();
                string jsonPayload = serializer.Serialize(radio);

                // 3. Сохраняем копию JSON в папку Exports рядом с XLL (в UTF-8 без BOM)
                string addInDir = Path.GetDirectoryName(ExcelDnaUtil.XllPath);
                string exportsDir = Path.Combine(addInDir, "Exports");
                Directory.CreateDirectory(exportsDir);
                string fileName = $"GP340_{radio.SerialNumber}_{DateTime.Now:yyyyMMdd_HHmmss}.json";
                //File.WriteAllText(Path.Combine(exportsDir, fileName), jsonPayload, new UTF8Encoding(false));

                // 4. Передаем JSON в ваш VBA-макрос активной книги (если макрос существует)
                try
                {
                    xlApp.Run("ImportRadioFromJson", jsonPayload);
                }
                catch
                {
                    // Если открыта пустая книга без VBA-макроса — просто пишем в активную ячейку
                    xlApp.ActiveCell.Value2 = jsonPayload;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка Motorola GP: " + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
