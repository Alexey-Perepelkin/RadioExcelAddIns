using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using ExcelDna.Integration;
using ExcelDna.Integration.CustomUI;

namespace Mototrbo.AddIn
{
    [ComVisible(true)]
    public class TrboRibbon : ExcelRibbon
    {
        public override string GetCustomUI(string RibbonID)
        {
            string ns = "http://schemas." + "microsoft.com" + "/office/2009/07/customui";
            return $@"<customUI xmlns='{ns}' xmlns:r='RadioToolsNamespace'>
              <ribbon>
                <tabs>
                  <tab idQ='r:TabRadioTools' label='Рации'>
                    <group id='GroupMototrbo' label='MOTOTRBO'>
                      <button id='BtnReadTrbo' 
                              label='Считать MOTOTRBO' 
                              size='large' 
                              imageMso='DirectRepliesTo' 
                              onAction='OnReadTrboClick' />
                    </group>
                  </tab>
                </tabs>
              </ribbon>
            </customUI>";
        }

        public void OnReadTrboClick(IRibbonControl control)
        {
            try
            {
                dynamic xlApp = ExcelDnaUtil.Application;

                // Определяем папку, откуда запущен текущий .xll на флешке
                string xllPath = ExcelDnaUtil.XllPath;
                string addInDir = Path.GetDirectoryName(xllPath);
                string bridgeExe = Path.Combine(addInDir, "MototrboBridge.exe");

                // Если 32-битный мост уже лежит рядом с XLL — запускаем его
                if (File.Exists(bridgeExe))
                {
                    string jsonOutput = RunMototrboBridge(bridgeExe, "192.168.10.1");
                    xlApp.ActiveCell.Value2 = jsonOutput;
                }
                else
                {
                    // Тестовый режим (пока MototrboBridge.exe не скопирован в папку)
                    xlApp.ActiveCell.Value2 = "Данные MOTOTRBO (тест): IP 192.168.10.1 | Канал 1";
                    MessageBox.Show(
                        "Кнопка MOTOTRBO сработала!\n\nДля реального чтения положите MototrboBridge.exe в папку:\n" + addInDir,
                        "MOTOTRBO",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка MOTOTRBO: " + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private string RunMototrboBridge(string exePath, string ipAddress)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = ipAddress,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            using (var process = Process.Start(psi))
            {
                string output = process.StandardOutput.ReadToEnd();
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit(15000);

                if (!string.IsNullOrWhiteSpace(error))
                    throw new Exception(error);

                return output.Trim();
            }
        }
    }
}
