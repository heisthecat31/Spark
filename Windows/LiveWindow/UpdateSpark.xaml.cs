using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Spark
{
    public partial class UpdateSparkControl : UserControl
    {
        private string _latestVersion = "";
        private string _currentVersion = "";
        private string _tempFolder = "";
        private string _appFolder = "";
        private List<ColorVersion> _availableVersions = new List<ColorVersion>();
        private string _selectedDownloadUrl = "";

        public class ColorVersion
        {
            public string DisplayName { get; set; }
            public string FileName { get; set; }
            public string DownloadUrl { get; set; }
        }

        public UpdateSparkControl()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            ColorVersionDropdown.SelectionChanged += ColorVersionDropdown_SelectionChanged;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _currentVersion = GetCurrentVersion();
            CurrentVersionText.Text = _currentVersion;

            _tempFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spark", "Temp");
            _appFolder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

            if (!Directory.Exists(_tempFolder))
            {
                Directory.CreateDirectory(_tempFolder);
            }

            ColorVersionDropdown.IsEnabled = false;
            DownloadUpdateButton.IsEnabled = false;
        }

        private string GetCurrentVersion()
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            return $"{version.Major}.{version.Minor}.{version.Build}";
        }

private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
{
    CheckUpdateButton.IsEnabled = false;
    StatusText.Text = "Checking for updates...";
    UpdateDetailsText.Text += $"[{DateTime.Now}] Checking for updates...\n";

    try
    {
        using (var client = new WebClient())
        {
            client.Headers.Add("User-Agent", "Spark-Updater");
            client.Headers.Add("Accept", "application/vnd.github.v3+json");

            // URL for the specific 'ignore' tag
            string latestReleaseUrl = "https://api.github.com/repos/heisthecat31/Spark/releases/tags/ignore";

            // Download the JSON
            string json = await client.DownloadStringTaskAsync(latestReleaseUrl);

            // 1. CREATE the 'release' variable here
            var release = JObject.Parse(json);
            
            // 2. NOW you can use it. 
            // We try to grab the "name" (Release Title) first.
            string titleName = release["name"]?.ToString();
            
            // If the title is empty, we fall back to the "tag_name"
            if (string.IsNullOrWhiteSpace(titleName))
            {
                titleName = release["tag_name"]?.ToString();
            }

            // Remove 'v' prefix if it exists (just in case)
            _latestVersion = titleName?.TrimStart('v') ?? "Unknown";

            LatestVersionText.Text = _latestVersion;

            var latestMatch = System.Text.RegularExpressions.Regex.Match(_latestVersion, @"\d+\.\d+(\.\d+)?");
            bool isNewer = latestMatch.Success &&
                Version.TryParse(latestMatch.Value, out Version latestVer) &&
                Version.TryParse(_currentVersion, out Version currentVer) &&
                latestVer > currentVer;

            if (!isNewer)
            {
                StatusText.Text = $"You're up to date (v{_currentVersion}).";
                UpdateDetailsText.Text += $"[{DateTime.Now}] No update available. Latest: {_latestVersion}, Current: {_currentVersion}\n";
                ColorVersionDropdown.IsEnabled = false;
                DownloadUpdateButton.IsEnabled = false;
                return;
            }

            StatusText.Text = $"Version found: {_latestVersion}";

            string releaseNotes = release["body"]?.ToString();
            UpdateDetailsText.Text += $"[{DateTime.Now}] Update found: {_latestVersion}\n";

            if (!string.IsNullOrEmpty(releaseNotes))
            {
                UpdateDetailsText.Text += $"Release Notes:\n{releaseNotes}\n";
            }

            await LoadAvailableVersions(release);
        }
    }
    catch (Exception ex)
    {
        StatusText.Text = "Error: Tag not found or API error.";
        UpdateDetailsText.Text += $"[{DateTime.Now}] Error: {ex.Message}\n";

        if (ex.Message.Contains("404")) {
            UpdateDetailsText.Text += "Somehow a 404, Bad! Get Bryson!\n";
        }
        
        ColorVersionDropdown.IsEnabled = false;
        DownloadUpdateButton.IsEnabled = false;
    }
    finally
    {
        CheckUpdateButton.IsEnabled = true;
    }
}

        private async Task LoadAvailableVersions(JObject release)
        {
            _availableVersions.Clear();
            ColorVersionDropdown.ItemsSource = null;

            try
            {
                var assets = release["assets"] as JArray;
                if (assets != null)
                {
                    foreach (var asset in assets)
                    {
                        string name = asset["name"]?.ToString();
                        string downloadUrl = asset["browser_download_url"]?.ToString();

                        // Look for Spark theme files but exclude SparkTTSCache.zip
                        if (name != null && downloadUrl != null && 
                            name.StartsWith("Spark", StringComparison.OrdinalIgnoreCase) && 
                            name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                            !name.Equals("SparkTTSCache.zip", StringComparison.OrdinalIgnoreCase))
                        {
                            string displayName = GetDisplayName(name);
                            _availableVersions.Add(new ColorVersion
                            {
                                DisplayName = displayName,
                                FileName = name,
                                DownloadUrl = downloadUrl
                            });
                        }
                    }
                }

                if (_availableVersions.Count > 0)
                {
                    Dispatcher.Invoke(() =>
                    {
                        ColorVersionDropdown.ItemsSource = _availableVersions;
                        ColorVersionDropdown.DisplayMemberPath = "DisplayName";
                        ColorVersionDropdown.SelectedValuePath = "DownloadUrl";

                        var defaultVersion = _availableVersions.FirstOrDefault(v =>
                            v.FileName.Equals("Spark.zip", StringComparison.OrdinalIgnoreCase));

                        if (defaultVersion != null)
                        {
                            ColorVersionDropdown.SelectedItem = defaultVersion;
                        }
                        else
                        {
                            ColorVersionDropdown.SelectedIndex = 0;
                        }

                        ColorVersionDropdown.IsEnabled = true;
                        DownloadUpdateButton.IsEnabled = true;

                        UpdateDetailsText.Text += $"[{DateTime.Now}] Found {_availableVersions.Count} theme version(s):\n";
                        foreach (var version in _availableVersions)
                        {
                            UpdateDetailsText.Text += $"[{DateTime.Now}]   • {version.DisplayName} ({version.FileName})\n";
                        }
                    });
                }
                else
                {
                    Dispatcher.Invoke(() =>
                    {
                        StatusText.Text = "No theme versions found in release";
                        ColorVersionDropdown.IsEnabled = false;
                        DownloadUpdateButton.IsEnabled = false;
                        UpdateDetailsText.Text += $"[{DateTime.Now}] Warning: No Spark*.zip theme files found in release\n";
                    });
                }
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    StatusText.Text = $"Error loading versions: {ex.Message}";
                    UpdateDetailsText.Text += $"[{DateTime.Now}] Error loading versions: {ex.Message}\n";
                });
            }
        }

        private string GetDisplayName(string fileName)
        {
            if (fileName.Equals("Spark.zip", StringComparison.OrdinalIgnoreCase))
                return "Default Theme";

            string baseName = Path.GetFileNameWithoutExtension(fileName);
            
            if (baseName.StartsWith("Spark", StringComparison.OrdinalIgnoreCase))
            {
                string themeName = baseName.Substring(5);
                if (string.IsNullOrWhiteSpace(themeName))
                    return "Default Theme";
                    
                return $"{themeName} Theme";
            }
            
            return baseName;
        }

        private void ColorVersionDropdown_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ColorVersionDropdown.SelectedItem != null)
            {
                var selectedVersion = (ColorVersion)ColorVersionDropdown.SelectedItem;
                _selectedDownloadUrl = selectedVersion.DownloadUrl;
                UpdateDetailsText.Text += $"[{DateTime.Now}] Selected: {selectedVersion.DisplayName}\n";
            }
        }

        private async void DownloadUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            if (ColorVersionDropdown.SelectedItem == null)
            {
                StatusText.Text = "Please select a theme version first";
                return;
            }

            var selectedVersion = (ColorVersion)ColorVersionDropdown.SelectedItem;

            try
            {
                DownloadUpdateButton.IsEnabled = false;
                CheckUpdateButton.IsEnabled = false;
                ColorVersionDropdown.IsEnabled = false;
                UpdateProgressBar.Visibility = Visibility.Visible;
                UpdateProgressBar.Value = 0;

                StatusText.Text = $"Downloading {selectedVersion.DisplayName}...";
                UpdateDetailsText.Text += $"[{DateTime.Now}] Starting download of {selectedVersion.DisplayName}...\n";

                string tempFilePath = Path.Combine(_tempFolder, selectedVersion.FileName);

                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "Spark-Updater");
                    
                    client.DownloadProgressChanged += (s, args) =>
                    {
                        Dispatcher.Invoke(() =>
                        {
                            UpdateProgressBar.Value = args.ProgressPercentage;
                            StatusText.Text = $"Downloading {selectedVersion.DisplayName}: {args.ProgressPercentage}%";
                        });
                    };

                    await client.DownloadFileTaskAsync(new Uri(_selectedDownloadUrl), tempFilePath);

                    Dispatcher.Invoke(() =>
                    {
                        StatusText.Text = "Download complete. Extracting and installing...";
                        UpdateDetailsText.Text += $"[{DateTime.Now}] Download complete. Extracting...\n";
                    });

                    await Task.Run(() => InstallUpdate(tempFilePath, selectedVersion.FileName));
                }
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    StatusText.Text = $"Error: {ex.Message}";
                    UpdateDetailsText.Text += $"[{DateTime.Now}] Error downloading {selectedVersion.DisplayName}: {ex.Message}\n";
                    ResetButtons();
                });
            }
        }

        private void InstallUpdate(string zipFilePath, string originalFileName)
        {
            try
            {
                string extractPath = Path.Combine(_tempFolder, "Spark_Extracted");

                if (Directory.Exists(extractPath))
                    Directory.Delete(extractPath, true);

                ZipFile.ExtractToDirectory(zipFilePath, extractPath);

                Dispatcher.Invoke(() =>
                {
                    UpdateDetailsText.Text += $"[{DateTime.Now}] Extracted to: {extractPath}\n";
                    StatusText.Text = "Finding actual files...";
                });

                string currentExe = Process.GetCurrentProcess().MainModule.FileName;
                string targetFolder = Path.GetDirectoryName(currentExe);

                Dispatcher.Invoke(() =>
                {
                    UpdateDetailsText.Text += $"[{DateTime.Now}] Target folder: {targetFolder}\n";
                    StatusText.Text = "Creating update script...";
                });

                string actualSourceFolder = FindActualSourceFolder(extractPath);

                string batchFile = Path.Combine(_tempFolder, "update_spark.bat");

                string batchContent = $@"
@echo off
setlocal enabledelayedexpansion
title Spark Updater

echo.
echo ============================================================
echo           SPARK UPDATE - {Path.GetFileNameWithoutExtension(originalFileName)}
echo ============================================================
echo.
echo Current folder: {targetFolder}
echo Source files:   {actualSourceFolder}
echo.

echo [1/4] Killing Spark...
taskkill /f /im Spark.exe >nul 2>&1
timeout /t 2 /nobreak >nul

echo [2/4] Cleaning old files...
cd /d ""{targetFolder}""
if errorlevel 1 (
    echo Error: Could not access target folder.
    pause
    exit
)

REM Delete all subdirectories except Temp (just in case)
for /d %%i in (*) do (
    if /i ""%%i"" neq ""Temp"" (
        echo   Deleting folder: %%i
        rmdir /s /q ""%%i"" >nul 2>&1
    )
)

REM Delete all files
echo   Deleting files...
del /f /q /s * >nul 2>&1

echo [3/4] Moving new files...
robocopy ""{actualSourceFolder}"" ""{targetFolder}"" /E /MOVE /IS /IT /MT:8 /R:3 /W:1 >nul

echo [4/4] Starting Spark...
cd /d ""{targetFolder}""
start """" Spark.exe

echo.
echo ============================================================
echo UPDATE COMPLETE!
echo ============================================================
timeout /t 2 /nobreak >nul

REM Delete this script and the temp extraction
if exist ""{extractPath}"" rmdir /s /q ""{extractPath}""
(goto) 2>nul & del ""%~f0""
exit
";

                File.WriteAllText(batchFile, batchContent);

                Dispatcher.Invoke(() =>
                {
                    UpdateDetailsText.Text += $"[{DateTime.Now}] Batch file created\n";
                    StatusText.Text = "Starting update...";
                });

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = batchFile,
                    WindowStyle = ProcessWindowStyle.Normal,
                    UseShellExecute = true,
                    WorkingDirectory = _tempFolder
                };

                Dispatcher.Invoke(() =>
                {
                    UpdateDetailsText.Text += $"[{DateTime.Now}] Launching update...\n";
                    
                    Process.Start(psi);
                    
                    Task.Delay(500).ContinueWith(t =>
                    {
                        Dispatcher.Invoke(() =>
                        {
                            SparkSettings.WaitForPendingSave();
                            Process.GetCurrentProcess().Kill();
                        });
                    });
                });
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    StatusText.Text = $"Installation failed: {ex.Message}";
                    UpdateDetailsText.Text += $"[{DateTime.Now}] Installation failed: {ex.Message}\n";
                    UpdateDetailsText.Text += $"[{DateTime.Now}] Stack: {ex.StackTrace}\n";
                    ResetButtons();
                });
            }
        }

        private string FindActualSourceFolder(string extractPath)
        {
            try
            {
                // Recursively search for Spark.exe to find the root folder of the application
                string[] files = Directory.GetFiles(extractPath, "Spark.exe", SearchOption.AllDirectories);
                if (files.Length > 0)
                {
                    string folder = Path.GetDirectoryName(files[0]);
                    if (!string.IsNullOrEmpty(folder))
                    {
                        return folder;
                    }
                }
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    UpdateDetailsText.Text += $"[{DateTime.Now}] Error finding source folder: {ex.Message}\n";
                });
            }

            return extractPath;
        }

        private async void DownloadTTSCacheButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DownloadTTSCacheButton.IsEnabled = false;
                TTSCacheStatus.Text = "Downloading TTS Cache...";

                string apiUrl = "https://api.github.com/repos/heisthecat31/Spark/releases/latest";
                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "Spark-Updater");
                    string json = await client.DownloadStringTaskAsync(apiUrl);
                    var release = JObject.Parse(json);

                    var assets = release["assets"] as JArray;
                    string ttsCacheUrl = "";

                    if (assets != null)
                    {
                        foreach (var asset in assets)
                        {
                            string name = asset["name"]?.ToString();
                            if (name != null && name.Equals("SparkTTSCache.zip", StringComparison.OrdinalIgnoreCase))
                            {
                                ttsCacheUrl = asset["browser_download_url"]?.ToString();
                                break;
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(ttsCacheUrl))
                    {
                        throw new Exception("SparkTTSCache.zip not found in release assets");
                    }

                    string ttsCacheFolder = TTSController.CacheFolder;

                    if (Directory.Exists(ttsCacheFolder))
                    {
                        Directory.Delete(ttsCacheFolder, true);
                    }

                    Directory.CreateDirectory(ttsCacheFolder);

                    string tempTtsZip = Path.Combine(ttsCacheFolder, "SparkTTSCache.zip");

                    await client.DownloadFileTaskAsync(new Uri(ttsCacheUrl), tempTtsZip);

                    ZipFile.ExtractToDirectory(tempTtsZip, ttsCacheFolder);
                    File.Delete(tempTtsZip);

                    Dispatcher.Invoke(() =>
                    {
                        TTSCacheStatus.Text = "TTS Cache downloaded successfully!";
                        UpdateDetailsText.Text += $"[{DateTime.Now}] TTS Cache downloaded to: {ttsCacheFolder}\n";
                        new MessageBox($"Success: TTS Cache downloaded and extracted to:\n{ttsCacheFolder}").Show();
                    });
                }
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    TTSCacheStatus.Text = $"Error: {ex.Message}";
                    UpdateDetailsText.Text += $"[{DateTime.Now}] TTS Cache error: {ex.Message}\n";
                    new MessageBox($"Error downloading TTS Cache: {ex.Message}").Show();
                });
            }
            finally
            {
                DownloadTTSCacheButton.IsEnabled = true;
            }
        }

        private async void DownloadHapticsFixButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (SparkSettings.instance == null || string.IsNullOrEmpty(SparkSettings.instance.echoVRPath))
                {
                    new MessageBox("Error: EchoVR Path is not set in Spark Settings. Please set it in the main settings first.").Show();
                    return;
                }

                string echoDir = Path.GetDirectoryName(SparkSettings.instance.echoVRPath);
                if (!Directory.Exists(echoDir))
                {
                    new MessageBox($"Error: EchoVR directory not found at:\n{echoDir}").Show();
                    return;
                }

                DownloadHapticsFixButton.IsEnabled = false;
                HapticsFixStatus.Text = "Downloading Haptics Fix...";
                UpdateDetailsText.Text += $"[{DateTime.Now}] Starting Haptics Fix download...\n";

                string url = "https://github.com/heisthecat31/EchoVR-Haptics/releases/download/haptics/HapticsFix.zip";
                string zipPath = Path.Combine(_tempFolder, "HapticsFix.zip");
                string extractPath = Path.Combine(_tempFolder, "HapticsFix_Extracted");

                using (WebClient client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "Spark-Updater");
                    await client.DownloadFileTaskAsync(new Uri(url), zipPath);
                }

                UpdateDetailsText.Text += $"[{DateTime.Now}] Download complete. Extracting...\n";

                if (Directory.Exists(extractPath))
                    Directory.Delete(extractPath, true);
                
                ZipFile.ExtractToDirectory(zipPath, extractPath);

                // Copy files
                string[] filesToCopy = { "dbgcore.dll", "haptics_config.txt" };
                foreach (string fileName in filesToCopy)
                {
                    string sourceFile = Path.Combine(extractPath, fileName);
                    string destFile = Path.Combine(echoDir, fileName);

                    if (File.Exists(sourceFile))
                    {
                        UpdateDetailsText.Text += $"[{DateTime.Now}] Copying {fileName} to {destFile}\n";
                        File.Copy(sourceFile, destFile, true);
                    }
                    else
                    {
                        UpdateDetailsText.Text += $"[{DateTime.Now}] Warning: {fileName} not found in zip.\n";
                    }
                }

                // Cleanup
                if (File.Exists(zipPath)) File.Delete(zipPath);
                if (Directory.Exists(extractPath)) Directory.Delete(extractPath, true);

                HapticsFixStatus.Text = "Haptics Fix installed successfully!";
                UpdateDetailsText.Text += $"[{DateTime.Now}] Haptics Fix installed successfully.\n";
                new MessageBox("Success: EchoVR Haptics Fix installed successfully!").Show();
            }
            catch (Exception ex)
            {
                HapticsFixStatus.Text = "Error installing fix.";
                UpdateDetailsText.Text += $"[{DateTime.Now}] Error installing Haptics Fix: {ex.Message}\n";
                new MessageBox($"Error installing Haptics Fix: {ex.Message}").Show();
            }
            finally
            {
                DownloadHapticsFixButton.IsEnabled = true;
            }
        }

        private async void DownloadCombatUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DownloadCombatUpdateButton.IsEnabled = false;
                
                Action<string> statusCallback = (msg) => 
                {
                    Dispatcher.Invoke(() => 
                    {
                        if (msg.StartsWith("Status: "))
                        {
                            CombatUpdateStatus.Text = msg.Substring(8);
                        }
                        else
                        {
                            UpdateDetailsText.Text += $"[{DateTime.Now}] {msg}\n";
                        }
                    });
                };

                await InstallCombatUpdateAsync(statusCallback);
            }
            finally
            {
                DownloadCombatUpdateButton.IsEnabled = true;
            }
        }

        public static async Task InstallCombatUpdateAsync(Action<string> statusCallback = null)
        {
            try
            {
                if (SparkSettings.instance == null || string.IsNullOrEmpty(SparkSettings.instance.echoVRPath))
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        new MessageBox("Error: EchoVR Path is not set in Spark Settings. Please set it in the main settings first.").Show();
                    });
                    return;
                }

                string echoDir = Path.GetDirectoryName(SparkSettings.instance.echoVRPath);
                if (!Directory.Exists(echoDir))
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        new MessageBox($"Error: EchoVR directory not found at:\n{echoDir}").Show();
                    });
                    return;
                }

                string targetBaseDir = Path.GetFullPath(Path.Combine(echoDir, "..", "..", "_data", "5932408047", "rad15", "win10"));

                if (!Directory.Exists(targetBaseDir))
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        new MessageBox($"Error: Combat update target directory not found at:\n{targetBaseDir}\nAre you sure Echo VR is fully installed?").Show();
                    });
                    return;
                }

                statusCallback?.Invoke("Status: Downloading Combat Update...");
                statusCallback?.Invoke("Starting Combat Update download...");

                string _tempFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spark", "Temp");
                if (!Directory.Exists(_tempFolder))
                {
                    Directory.CreateDirectory(_tempFolder);
                }

                string url = "https://github.com/heisthecat31/EchoVR-Updater/releases/download/combat/combatmod.zip";
                string zipPath = Path.Combine(_tempFolder, "combatmod.zip");
                string extractPath = Path.Combine(_tempFolder, "CombatMod_Extracted");

                using (WebClient client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "Spark-Updater");
                    await client.DownloadFileTaskAsync(new Uri(url), zipPath);
                }

                statusCallback?.Invoke("Download complete. Extracting...");

                if (Directory.Exists(extractPath))
                    Directory.Delete(extractPath, true);
                
                ZipFile.ExtractToDirectory(zipPath, extractPath);

                // Copy files recursively
                void CopyDirectory(string sourceDir, string destinationDir)
                {
                    var dir = new DirectoryInfo(sourceDir);
                    if (!dir.Exists) return;

                    Directory.CreateDirectory(destinationDir);

                    foreach (FileInfo file in dir.GetFiles())
                    {
                        string targetFilePath = Path.Combine(destinationDir, file.Name);
                        file.CopyTo(targetFilePath, true);
                        statusCallback?.Invoke($"Copying {file.Name} to {destinationDir}");
                    }

                    foreach (DirectoryInfo subDir in dir.GetDirectories())
                    {
                        string newDestinationDir = Path.Combine(destinationDir, subDir.Name);
                        CopyDirectory(subDir.FullName, newDestinationDir);
                    }
                }

                CopyDirectory(extractPath, targetBaseDir);

                // Cleanup
                if (File.Exists(zipPath)) File.Delete(zipPath);
                if (Directory.Exists(extractPath)) Directory.Delete(extractPath, true);

                statusCallback?.Invoke("Status: Combat Update installed successfully!");
                statusCallback?.Invoke("Combat Update installed successfully.");
                
                Application.Current.Dispatcher.Invoke(() =>
                {
                    new MessageBox("Success: Combat Update installed successfully!").Show();
                });
            }
            catch (Exception ex)
            {
                statusCallback?.Invoke("Status: Error installing Combat Update.");
                statusCallback?.Invoke($"Error installing Combat Update: {ex.Message}");
                Application.Current.Dispatcher.Invoke(() =>
                {
                    new MessageBox($"Error installing Combat Update: {ex.Message}").Show();
                });
            }
        }

        private void OpenTempFolderButton_Click(object sender, RoutedEventArgs e)
        {
            if (Directory.Exists(_tempFolder))
            {
                Process.Start("explorer.exe", _tempFolder);
            }
        }

        private void ResetButtons()
        {
            DownloadUpdateButton.IsEnabled = true;
            CheckUpdateButton.IsEnabled = true;
            ColorVersionDropdown.IsEnabled = true;
            UpdateProgressBar.Visibility = Visibility.Collapsed;
        }

        public static async Task CheckForUpdatesBackgroundAsync()
        {
            try
            {
                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "Spark-Updater");
                    client.Headers.Add("Accept", "application/vnd.github.v3+json");

                    string latestReleaseUrl = "https://api.github.com/repos/heisthecat31/Spark/releases/tags/ignore";

                    string json = await client.DownloadStringTaskAsync(latestReleaseUrl);

                    var release = JObject.Parse(json);
                    
                    string titleName = release["name"]?.ToString();
                    if (string.IsNullOrWhiteSpace(titleName))
                    {
                        titleName = release["tag_name"]?.ToString();
                    }

                    string latestVersionStr = "0.0.0";
                    var match = System.Text.RegularExpressions.Regex.Match(titleName ?? "", @"\d+\.\d+(\.\d+)?");
                    if (match.Success)
                    {
                        latestVersionStr = match.Value;
                    }
                    
                    var currentAssemblyVersion = Assembly.GetExecutingAssembly().GetName().Version;
                    string currentVersionStr = $"{currentAssemblyVersion.Major}.{currentAssemblyVersion.Minor}.{currentAssemblyVersion.Build}";

                    Logger.Error($"[Updater] Parsed latestVersionStr: {latestVersionStr} from release name '{titleName}'");
                    Logger.Error($"[Updater] Parsed currentVersionStr: {currentVersionStr}");

                    if (latestVersionStr.Equals(SparkSettings.instance.ignoredUpdateVersion, StringComparison.OrdinalIgnoreCase))
                    {
                        Logger.Error($"[Updater] Skipping update check because version {latestVersionStr} is marked as ignored.");
                        return;
                    }

                    if (Version.TryParse(latestVersionStr, out Version latestVersion) &&
                        Version.TryParse(currentVersionStr, out Version currentVersion))
                    {
                        Logger.Error($"[Updater] Comparing versions: latest {latestVersion} vs current {currentVersion}. Result: latest > current = {latestVersion > currentVersion}");
                        if (latestVersion > currentVersion)
                        {
                            string downloadUrl = null;
                            string zipFileName = "Spark.zip";
                            var assets = release["assets"] as JArray;
                            if (assets != null)
                            {
                                var targetAsset = assets.FirstOrDefault(asset =>
                                    "Spark.zip".Equals(asset["name"]?.ToString(), StringComparison.OrdinalIgnoreCase));
                                    
                                if (targetAsset == null)
                                {
                                    targetAsset = assets.FirstOrDefault(asset =>
                                    {
                                        string name = asset["name"]?.ToString();
                                        return name != null &&
                                               name.StartsWith("Spark", StringComparison.OrdinalIgnoreCase) &&
                                               name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                                               !name.Equals("SparkTTSCache.zip", StringComparison.OrdinalIgnoreCase);
                                    });
                                }
                                
                                if (targetAsset != null)
                                {
                                    downloadUrl = targetAsset["browser_download_url"]?.ToString();
                                    zipFileName = targetAsset["name"]?.ToString();
                                }
                            }

                            if (!string.IsNullOrEmpty(downloadUrl))
                            {
                                string changelog = release["body"]?.ToString() ?? "No release notes provided.";

                                Application.Current.Dispatcher.Invoke(() =>
                                {
                                    var prompt = new UpdatePromptWindow(latestVersionStr, changelog, downloadUrl, zipFileName);
                                    prompt.Show();
                                    prompt.Focus();
                                });
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Updater] Background update check failed: {ex.Message}\n{ex.StackTrace}");
            }
        }
    }
}