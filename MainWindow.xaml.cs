using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace OnboardingWizard
{
    public partial class MainWindow : Window
    {
        private int _step = 0;
        private readonly string _logPath;

        // Ny state för "Förstudie först"
        private bool _analysisDone = false;

        // För att slippa logg-loop/spam
        private bool _mdmInfoLogged = false;
        private bool _entraInfoLogged = false;

        // Spara analysresultat (för spärrar & sammanfattning)
        private bool _azureJoined;
        private bool _domainJoined;
        private bool _workplaceJoined;
        private bool _mdmLikely;

        public MainWindow()
        {
            InitializeComponent();

            _logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "OnboardingWizard",
                "logs",
                $"onboarding_{DateTime.Now:yyyyMMdd_HHmmss}.log"
            );

            var logDir = Path.GetDirectoryName(_logPath);
            if (!string.IsNullOrWhiteSpace(logDir))
                Directory.CreateDirectory(logDir);

            // Defaults
            PpkgPath.Text = @"C:\Temp\enroll.ppkg";
            HashOutDir.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "AutopilotHash");

            // Default mode (men låst tills analys)
            // ModeMdm.IsChecked = true; 

            RenderStep();
            ApplyUiState();
        }

        // =========================
        // UI / Steps
        // =========================

        private void RenderStep()
        {
            BackBtn.IsEnabled = _step > 0;

            // Visa/dölj paneler per steg
            ModePanel.Visibility = (_step <= 1) ? Visibility.Visible : Visibility.Collapsed;
            OptionalPanel.Visibility = (_step == 2) ? Visibility.Visible : Visibility.Collapsed;

            switch (_step)
            {
                case 0:
                    TitleText.Text = "Steg 1: Förstudie & val";
                    BodyText.Text =
                        "1) Klicka först på 'Analysera datorn (Förstudie)'\n" +
                        "2) Välj sedan Alternativ 1 eller 2\n" +
                        "3) Klicka 'Nästa' för att fortsätta.\n\n" +
                        "Förstudien kontrollerar:\n" +
                        "• Om datorn redan är ansluten (Entra/AzureAD/Domain)\n" +
                        "• Om den redan verkar vara MDM/Intune-enrollad\n" +
                        "• Om guiden körs med admin-rättigheter";
                    NextBtn.Content = "Nästa";
                    break;

                case 1:
                    TitleText.Text = "Steg 2: Enrollment (Windows)";
                    BodyText.Text =
                        "Detta steg öppnar Windows inbyggda flöde.\n\n" +
                        "• Alternativ 1: öppnar MDM enrollment\n" +
                        "• Alternativ 2: öppnar Work/School → Connect (Entra Join)\n\n" +
                        "Följ instruktionerna på skärmen och kom sedan tillbaka hit.";
                    NextBtn.Content = "Öppna";
                    break;

                case 2:
                    TitleText.Text = "Steg 3: Valfria moment";
                    BodyText.Text =
                        "Här kan IT (valfritt) köra:\n" +
                        "• Provisioning package (.ppkg)\n" +
                        "• Autopilot hash (CSV)\n\n" +
                        "Tryck 'Kör' för att köra valda moment.";
                    NextBtn.Content = "Kör";
                    break;

                case 3:
                    TitleText.Text = "Klart";
                    BodyText.Text =
                        "Guiden är klar.\n\n" +
                        "Om enrollment blev korrekt kommer policyer och appar börja tillämpas via Intune.\n\n" +
                        $"Logg sparad: {_logPath}";
                    NextBtn.Content = "Stäng";
                    break;
            }

            ApplyUiState();
        }

        private void ApplyUiState()
        {
            // Steg 0: kräver analys innan man får välja & klicka Nästa
            if (_step == 0)
            {
                AnalyzeBtn.IsEnabled = true;

                ModeMdm.IsEnabled = _analysisDone;
                ModeEntraJoin.IsEnabled = _analysisDone;

                // Nästa låst tills analys klar + ett val finns
                NextBtn.IsEnabled = _analysisDone && (ModeMdm.IsChecked == true || ModeEntraJoin.IsChecked == true);
            }
            else
            {
                AnalyzeBtn.IsEnabled = false;
                NextBtn.IsEnabled = true;
                ModeMdm.IsEnabled = true;
                ModeEntraJoin.IsEnabled = true;
            }

            // Spärra Alternativ 2 om datorn redan är joined (för att skydda kunden)
            if (_analysisDone)
            {
                bool shouldBlockEntraJoin = _azureJoined || _domainJoined;
                if (shouldBlockEntraJoin)
                {
                    ModeEntraJoin.IsEnabled = false;

                    // 1) Om Alternativ 2 råkar vara valt: tvinga tillbaka till Alternativ 1
                    if (ModeEntraJoin.IsChecked == true)
                    {
                        ModeMdm.IsChecked = true;

                        // Logga info för Alt 1 en gång (om det inte redan skett)
                        if (!_mdmInfoLogged)
                        {
                            _mdmInfoLogged = true;
                            LogInfoForMdmOption();
                        }
                    }

                    // 2) Om inget val är gjort (efter förstudie): välj Alt 1 automatiskt + logga info en gång
                    if (ModeMdm.IsChecked != true && ModeEntraJoin.IsChecked != true)
                    {
                        ModeMdm.IsChecked = true;

                        if (!_mdmInfoLogged)
                        {
                            _mdmInfoLogged = true;
                            LogInfoForMdmOption();
                        }
                    }
                }
            }

            BackBtn.IsEnabled = _step > 0;
        }


        // =========================
        // Events
        // =========================

        private async void AnalyzeBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                AnalyzeBtn.IsEnabled = false;
                AppendLog("================================");
                AppendLog("FÖRSTUDIE – START");
                AppendLog("================================");

                bool isAdmin = IsRunningAsAdmin();
                AppendLog("Admin: " + (isAdmin ? "Ja" : "Nej"));
                if (!isAdmin)
                {
                    MessageBox.Show(
                        "Guiden körs inte som administratör.\n\n" +
                        "Vissa steg (t.ex. provisioning package och vissa installationer) kan misslyckas.\n\n" +
                        "Tips: Högerklicka → Kör som administratör.",
                        "Behörighet",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning
                    );
                }

                // Join-status via dsregcmd
                AppendLog("Kontrollerar join-status (dsregcmd /status)...");
                var dsregText = await GetDsregStatusAsync();

                _azureJoined = ContainsYes(dsregText, "AzureAdJoined");
                _domainJoined = ContainsYes(dsregText, "DomainJoined");
                _workplaceJoined = ContainsYes(dsregText, "WorkplaceJoined");

                AppendLog($"Resultat: AzureAdJoined={_azureJoined}, DomainJoined={_domainJoined}, WorkplaceJoined={_workplaceJoined}");

                // MDM/Intune indikator via registry (robust)
                AppendLog("Kontrollerar om MDM/Intune verkar vara aktivt (registry)...");
                _mdmLikely = IsMdmEnrollmentLikely();
                AppendLog("MDM/Intune indikation: " + (_mdmLikely ? "Ja (troligen enrollad)" : "Nej (ingen tydlig indikation)"));

                AppendLog("================================");
                AppendLog("FÖRSTUDIE – KLAR");
                AppendLog("================================");

                // Varningar (men låt användaren fortsätta om IT vill)
                if (_azureJoined || _domainJoined || _workplaceJoined)
                {
                    MessageBox.Show(
                        "Den här datorn verkar redan vara ansluten till en organisation.\n\n" +
                        $"AzureAdJoined: {(_azureJoined ? "YES" : "NO")}\n" +
                        $"DomainJoined: {(_domainJoined ? "YES" : "NO")}\n" +
                        $"WorkplaceJoined: {(_workplaceJoined ? "YES" : "NO")}\n\n" +
                        "Om den redan är korrekt ansluten och hanterad behöver du normalt inte köra onboarding igen.\n" +
                        "Kontakta IT om du är osäker.",
                        "Redan ansluten (information)",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information
                    );
                }

                if (_mdmLikely)
                {
                    MessageBox.Show(
                        "Den här datorn verkar redan ha spår av MDM/Intune-enrollment.\n\n" +
                        "Det betyder ofta att den redan är hanterad.\n" +
                        "Kontakta IT om du är osäker.",
                        "MDM/Intune (information)",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information
                    );
                }

                _analysisDone = true;

                StatusText.Text = "Status: Klar";
                StatusText.Foreground = System.Windows.Media.Brushes.Green;

                // Efter analys: resetta “info loggad” så vi kan logga 1 gång per val
                _mdmInfoLogged = false;
                _entraInfoLogged = false;

                AppendLog("Välj nu onboarding-typ (Alternativ 1 eller 2) och klicka 'Nästa'.");

                ApplyUiState();
            }
            catch (Exception ex)
            {
                AppendLog("FEL (förstudie): " + ex.Message);
                MessageBox.Show(ex.ToString(), "Fel", MessageBoxButton.OK, MessageBoxImage.Error);
                AnalyzeBtn.IsEnabled = true;
            }
        }

        private void ModeRadio_Checked(object sender, RoutedEventArgs e)
        {
            // Logga inte val/info innan analysen är klar
            if (!_analysisDone) return;

            // Efter val: aktivera Nästa
            ApplyUiState();

            // Logga info om alternativet MAX 1 gång
            if (ModeMdm.IsChecked == true && !_mdmInfoLogged)
            {
                _mdmInfoLogged = true;
                LogInfoForMdmOption();
            }
            else if (ModeEntraJoin.IsChecked == true && !_entraInfoLogged)
            {
                _entraInfoLogged = true;
                LogInfoForEntraJoinOption();
            }
        }

        private async void NextBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                switch (_step)
                {
                    case 0:
                        if (!_analysisDone)
                        {
                            MessageBox.Show(
                                "Kör först 'Analysera datorn (Förstudie)' innan du fortsätter.",
                                "Förstudie krävs",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information
                            );
                            return;
                        }

                        _step++;
                        RenderStep();
                        break;

                    case 1:
                        if (ModeEntraJoin.IsChecked == true)
                        {
                            AppendLog("Öppnar Work/School (Entra ID Join)...");
                            Process.Start(new ProcessStartInfo("ms-settings:workplace")
                            {
                                UseShellExecute = true
                            });

                            MessageBox.Show(
                                "Inställningar öppnas nu.\n\n" +
                                "Gör så här:\n" +
                                "1) Klicka 'Connect'\n" +
                                "2) Logga in med jobbkonto\n" +
                                "3) Välj att ansluta/join till organisationen (Entra ID)\n\n" +
                                "När du är klar: kom tillbaka hit och fortsätt.",
                                "Instruktion: Entra ID Join",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information
                            );
                        }
                        else
                        {
                            AppendLog("Öppnar Windows MDM enrollment...");
                            Process.Start(new ProcessStartInfo("ms-device-enrollment:?mode=mdm")
                            {
                                UseShellExecute = true
                            });

                            MessageBox.Show(
                                "Enrollment-flöde öppnas nu.\n\n" +
                                "Logga in med jobbkonto och följ instruktionerna.\n\n" +
                                "När du är klar: kom tillbaka hit och fortsätt.",
                                "Instruktion: Intune/MDM enrollment",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information
                            );
                        }

                        _step++;
                        RenderStep();
                        break;

                    case 2:
                        NextBtn.IsEnabled = false;
                        BackBtn.IsEnabled = false;

                        if (DoPpkg.IsChecked == true)
                            await RunProvisioningPackageAsync(PpkgPath.Text);

                        if (DoHash.IsChecked == true)
                            await CollectAutopilotHashAsync(HashOutDir.Text);

                        AppendLog("Valda moment klara.");
                        _step++;
                        RenderStep();

                        NextBtn.IsEnabled = true;
                        BackBtn.IsEnabled = true;
                        break;

                    case 3:
                        Close();
                        break;
                }
            }
            catch (Exception ex)
            {
                AppendLog("FEL: " + ex.Message);
                MessageBox.Show(ex.ToString(), "Fel", MessageBoxButton.OK, MessageBoxImage.Error);
                NextBtn.IsEnabled = true;
                BackBtn.IsEnabled = true;
            }
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_step > 0) _step--;
            RenderStep();
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // =========================
        // Log info blocks (1 gång)
        // =========================

        private void LogInfoForMdmOption()
        {
            AppendLog("--------------------------------");
            AppendLog("Du har valt: Alternativ 1 – Intune/MDM enrollment (rekommenderat)");
            AppendLog("✔ Detta alternativ påverkar inte ditt arbete:");
            AppendLog("  - Dina filer behålls");
            AppendLog("  - Dina program behålls");
            AppendLog("  - Du behåller samma Windows-inloggning");
            AppendLog("✔ Passar för:");
            AppendLog("  - Lokalt konto");
            AppendLog("  - Privat Microsoft-konto");
            AppendLog("  - Jobb-/företagskonto (t.ex. namn@företag.se)");
            AppendLog("ℹ Vad som händer:");
            AppendLog("  - Datorn kopplas till företagets IT-hantering (Intune)");
            AppendLog("  - IT kan skicka ut appar och säkerhetspolicys");
            AppendLog("✖ Vad som INTE händer:");
            AppendLog("  - Datorn raderas inte (ingen wipe)");
            AppendLog("  - Ingen ominstallation sker");
            AppendLog("--------------------------------");
        }

        private void LogInfoForEntraJoinOption()
        {
            AppendLog("--------------------------------");
            AppendLog("Du har valt: Alternativ 2 – Entra ID Join (avancerat)");
            AppendLog("⚠ Detta alternativ kan ge mer påverkan för användaren:");
            AppendLog("  - Windows-inloggning kan ändras till jobbkonto");
            AppendLog("  - En ny användarprofil kan skapas");
            AppendLog("  - Utloggning/omstart kan krävas");
            AppendLog("✔ Fördelar:");
            AppendLog("  - Jobbkonto används direkt vid Windows-inloggning");
            AppendLog("  - Starkare standardisering och kontroll för IT");
            AppendLog("✖ Nackdelar:");
            AppendLog("  - Mer förändring för användaren");
            AppendLog("  - Rekommenderas endast om IT har instruerat detta");
            AppendLog("OBS: Alternativ 2 wipar INTE automatiskt datorn, men kan innebära ny profil och mer omställning.");
            AppendLog("--------------------------------");
        }

        // =========================
        // Checks
        // =========================

        private static bool IsRunningAsAdmin()
        {
            return new WindowsPrincipal(WindowsIdentity.GetCurrent())
                .IsInRole(WindowsBuiltInRole.Administrator);
        }

        private async Task<string> GetDsregStatusAsync()
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c dsregcmd /status",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = new Process { StartInfo = psi };
            proc.Start();

            string stdout = await proc.StandardOutput.ReadToEndAsync();
            string stderr = await proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();

            if (proc.ExitCode != 0)
                throw new Exception("dsregcmd misslyckades: " + stderr);

            return stdout;
        }

        private static bool ContainsYes(string text, string key)
        {
            string needle = key + " : YES";
            return text.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Robust MDM/Intune-check:
        /// TRUE endast om vi hittar URL-värden och de pekar mot Intune (manage.microsoft.com).
        /// </summary>
        private static bool IsMdmEnrollmentLikely()
        {
            try
            {
                using var enrollments = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Enrollments");
                if (enrollments == null) return false;

                foreach (var subName in enrollments.GetSubKeyNames())
                {
                    using var e = enrollments.OpenSubKey(subName);
                    if (e == null) continue;

                    var dsc = e.GetValue("DiscoveryServiceFullURL") as string;
                    var mdmUrl = e.GetValue("MDMEnrollmentURL") as string;
                    var authUrl = e.GetValue("AuthServiceURL") as string;

                    bool anyUrl =
                        !string.IsNullOrWhiteSpace(dsc) ||
                        !string.IsNullOrWhiteSpace(mdmUrl) ||
                        !string.IsNullOrWhiteSpace(authUrl);

                    if (!anyUrl) continue;

                    if (ContainsIntuneUrl(dsc) || ContainsIntuneUrl(mdmUrl) || ContainsIntuneUrl(authUrl))
                        return true;
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        private static bool ContainsIntuneUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            return url.Contains("manage.microsoft.com", StringComparison.OrdinalIgnoreCase);
        }

        // =========================
        // Actions (Motor = oförändrad)
        // =========================

        private async Task RunProvisioningPackageAsync(string ppkgPath)
        {
            if (string.IsNullOrWhiteSpace(ppkgPath) || !File.Exists(ppkgPath))
                throw new FileNotFoundException("Hittar inte .ppkg-filen", ppkgPath);

            AppendLog($"Kör provisioning package: {ppkgPath}");

            string args = $"/Online /Add-ProvisioningPackage /PackagePath:\"{ppkgPath}\" /Quiet /NoRestart";
            await RunProcessAsync("dism.exe", args);

            AppendLog("Provisioning package applicerad. (En omstart kan krävas.)");
        }

        private async Task CollectAutopilotHashAsync(string outDir)
        {
            Directory.CreateDirectory(outDir);
            string outCsv = Path.Combine(outDir, $"{Environment.MachineName}_autopilot.csv");

            AppendLog("Samlar Autopilot hash...");

            string ps = @"
$ErrorActionPreference = 'Stop'
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
if (-not (Get-Command Get-WindowsAutopilotInfo.ps1 -ErrorAction SilentlyContinue)) {
    Install-Script -Name Get-WindowsAutopilotInfo -Force
}
Get-WindowsAutopilotInfo.ps1 -OutputFile '" + outCsv.Replace("'", "''") + @"'
";

            await RunPowerShellAsync(ps);

            AppendLog($"Hash klar. CSV sparad: {outCsv}");
        }

        private async Task RunPowerShellAsync(string script)
        {
            string tempPs1 = Path.Combine(Path.GetTempPath(), $"onboarding_{Guid.NewGuid():N}.ps1");
            await File.WriteAllTextAsync(tempPs1, script, Encoding.UTF8);

            try
            {
                await RunProcessAsync("powershell.exe",
                    $"-NoProfile -ExecutionPolicy Bypass -File \"{tempPs1}\"");
            }
            finally
            {
                try { File.Delete(tempPs1); } catch { /* ignore */ }
            }
        }

        private async Task RunProcessAsync(string fileName, string args)
        {
            AppendLog($"> {fileName} {args}");

            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = new Process { StartInfo = psi };
            proc.Start();

            string stdOut = await proc.StandardOutput.ReadToEndAsync();
            string stdErr = await proc.StandardError.ReadToEndAsync();

            await proc.WaitForExitAsync();

            if (!string.IsNullOrWhiteSpace(stdOut)) AppendLog(stdOut.Trim());
            if (!string.IsNullOrWhiteSpace(stdErr)) AppendLog(stdErr.Trim());

            if (proc.ExitCode != 0)
                throw new Exception($"{fileName} exit code {proc.ExitCode}");
        }

        private void AppendLog(string message)
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {message}";

            // UI-logg
            LogBox.AppendText(line + Environment.NewLine);
            LogBox.ScrollToEnd();

            // Fil-logg (extra safe)
            if (!string.IsNullOrWhiteSpace(_logPath))
            {
                try
                {
                    File.AppendAllText(_logPath, line + Environment.NewLine);
                }
                catch
                {
                    // Om filskrivning failar vill vi inte krascha appen
                }
            }
        }
    }
}
