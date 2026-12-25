// SpeakerBalanceKeeper
// Keeps a fixed left/right channel offset on the laptop's built-in speakers.
// Left is attenuated by `left_cut_db` dB relative to the right channel, at any master volume.
// When wired headphones are plugged into the shared Realtek jack, the cut is released
// automatically (left = right); it is re-applied when the headphones are unplugged.
// Other outputs (Bluetooth/USB/HDMI) are separate endpoints and are never touched.
// No installation, no admin rights. Compiled with .NET Framework csc.exe.

using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace SpeakerBalanceKeeper
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject
    {
    }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float scalar, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float scalar);
        [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float scalar, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float scalar);
        [PreserveSig] int SetMute(bool mute, ref Guid ctx);
        [PreserveSig] int GetMute(out bool mute);
    }

    internal static class Program
    {
        private const string DefaultEndpointId = "{0.0.0.00000000}.{2c6e3f38-6764-4346-9201-841858aa0f3e}";
        private const double DefaultLeftCutDb = 30.78; // Windows balance: Left 12% vs Right 100%
        private const double ToleranceDb = 0.12;
        private const float LowestUsableTargetDb = -56.0f;
        private const int PollMilliseconds = 750;
        // Realtek combo-jack status stored in the endpoint's FxProperties:
        // 1 = wired headphones plugged into the jack, 0 = internal speakers.
        private const string HeadphonePlugFlag =
            "{3BA0CD54-830F-4551-A6EB-F3EAB68E3700},4";

        private static string _endpointId = DefaultEndpointId;
        private static double _leftCutDb = DefaultLeftCutDb;
        private static string _logPath;
        private static DateTime _lastErrorLog = DateTime.MinValue;
        private static bool _lowVolumeSkipLogged;
        private static bool? _lastHeadphones;

        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\SpeakerBalanceKeeper", out createdNew))
            {
                if (!createdNew)
                    return;

                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SpeakerBalanceKeeper");
                try
                {
                    Directory.CreateDirectory(dir);
                    _logPath = Path.Combine(dir, "balance.log");
                    LoadConfig(Path.Combine(dir, "config.ini"));
                    Run();
                }
                catch (Exception ex)
                {
                    Log("Fatal: " + ex.Message);
                }
            }
        }

        private static void LoadConfig(string path)
        {
            if (!File.Exists(path))
                return;

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                    continue;
                int eq = line.IndexOf('=');
                if (eq <= 0)
                    continue;

                string key = line.Substring(0, eq).Trim();
                string value = line.Substring(eq + 1).Trim();

                if (string.Equals(key, "left_cut_db", StringComparison.OrdinalIgnoreCase))
                {
                    double parsed;
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                        && parsed >= 0.0 && parsed <= 60.0)
                    {
                        _leftCutDb = parsed;
                    }
                }
                else if (string.Equals(key, "endpoint_id", StringComparison.OrdinalIgnoreCase)
                         && value.Length > 0)
                {
                    _endpointId = value;
                }
            }
        }

        private static void Run()
        {
            Log("Started. endpoint=" + _endpointId + " left_cut_db=" + _leftCutDb.ToString("0.00", CultureInfo.InvariantCulture));
            while (true)
            {
                try
                {
                    Enforce();
                }
                catch (Exception ex)
                {
                    if ((DateTime.UtcNow - _lastErrorLog).TotalSeconds > 300)
                    {
                        _lastErrorLog = DateTime.UtcNow;
                        Log("Error: " + ex.Message);
                    }
                }
                Thread.Sleep(PollMilliseconds);
            }
        }

        private static void Enforce()
        {
            var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
            IMMDevice device = null;
            object volumeObject = null;
            try
            {
                int hr = enumerator.GetDevice(_endpointId, out device);
                if (hr != 0 || device == null)
                {
                    string fallbackId = FindFallbackEndpointId();
                    if (fallbackId == null)
                        return;
                    _endpointId = fallbackId;
                    hr = enumerator.GetDevice(_endpointId, out device);
                    if (hr != 0 || device == null)
                        return;
                    Log("Resolved endpoint: " + _endpointId);
                }

                Guid iid = typeof(IAudioEndpointVolume).GUID;
                hr = device.Activate(ref iid, 23, IntPtr.Zero, out volumeObject);
                if (hr != 0 || volumeObject == null)
                    return;

                var volume = (IAudioEndpointVolume)volumeObject;
                uint channels;
                if (volume.GetChannelCount(out channels) != 0 || channels < 2)
                    return;

                float rightDb;
                if (volume.GetChannelVolumeLevel(1, out rightDb) != 0)
                    return;
                if (float.IsNaN(rightDb) || rightDb <= -60.0f)
                    return;

                bool headphones = ReadHeadphonePlugFlag();
                if (!_lastHeadphones.HasValue || _lastHeadphones.Value != headphones)
                {
                    _lastHeadphones = headphones;
                    _lowVolumeSkipLogged = false;
                    Log(headphones
                        ? "Headphones plugged in - releasing balance (left = right)."
                        : "Headphones unplugged - speaker balance cut active.");
                }

                float leftDb;
                if (volume.GetChannelVolumeLevel(0, out leftDb) != 0)
                    return;

                float desiredOffset = headphones ? 0.0f : -(float)_leftCutDb;
                float targetLeftDb = rightDb + desiredOffset;

                if (!headphones && targetLeftDb < LowestUsableTargetDb)
                {
                    if (!_lowVolumeSkipLogged)
                    {
                        _lowVolumeSkipLogged = true;
                        Log("Master volume too low to apply speaker balance; waiting for volume to rise.");
                    }
                    return;
                }
                _lowVolumeSkipLogged = false;

                float currentOffset = leftDb - rightDb;
                if (Math.Abs(currentOffset - desiredOffset) <= ToleranceDb)
                    return;

                Guid context = Guid.Empty;
                hr = volume.SetChannelVolumeLevel(0, targetLeftDb, ref context);
                if (hr != 0)
                {
                    Log("SetChannelVolumeLevel failed: 0x" + hr.ToString("X8"));
                    return;
                }

                float newLeftDb;
                float newRightDb;
                volume.GetChannelVolumeLevel(0, out newLeftDb);
                volume.GetChannelVolumeLevel(1, out newRightDb);
                Log((headphones ? "Balance released (headphones): " : "Applied left cut (speakers): ")
                    + "L=" + newLeftDb.ToString("0.00", CultureInfo.InvariantCulture)
                    + " dB, R=" + newRightDb.ToString("0.00", CultureInfo.InvariantCulture)
                    + " dB, offset=" + (newLeftDb - newRightDb).ToString("0.00", CultureInfo.InvariantCulture)
                    + " dB");
            }
            finally
            {
                if (volumeObject != null)
                    Marshal.ReleaseComObject(volumeObject);
                if (device != null)
                    Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(enumerator);
            }
        }

        private static bool ReadHeadphonePlugFlag()
        {
            try
            {
                int start = _endpointId.LastIndexOf('{');
                if (start < 0)
                    return false;
                string guid = _endpointId.Substring(start);
                using (RegistryKey fx = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\"
                    + guid + @"\FxProperties"))
                {
                    if (fx == null)
                        return false;
                    object value = fx.GetValue(HeadphonePlugFlag);
                    if (value is int)
                        return (int)value == 1;
                    if (value is uint)
                        return (uint)value == 1;
                    return false;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string FindFallbackEndpointId()
        {
            try
            {
                using (RegistryKey render = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render"))
                {
                    if (render == null)
                        return null;

                    foreach (string guid in render.GetSubKeyNames())
                    {
                        using (RegistryKey key = render.OpenSubKey(guid))
                        {
                            if (key == null)
                                continue;
                            object state = key.GetValue("DeviceState");
                            if (!(state is int) || (int)state != 1)
                                continue;

                            using (RegistryKey props = key.OpenSubKey("Properties"))
                            {
                                if (props == null)
                                    continue;
                                string desc = props.GetValue(
                                    "{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string ?? string.Empty;
                                string provider = props.GetValue(
                                    "{b3f8fa53-0004-438e-9003-51a46e139bfc},6") as string ?? string.Empty;
                                if (desc.IndexOf("Speaker", StringComparison.OrdinalIgnoreCase) >= 0
                                    && provider.IndexOf("Realtek", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    return "{0.0.0.00000000}." + guid;
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // ignored; will retry on the next poll
            }
            return null;
        }

        private static void Log(string message)
        {
            if (string.IsNullOrEmpty(_logPath))
                return;
            try
            {
                FileInfo info = new FileInfo(_logPath);
                if (info.Exists && info.Length > 262144)
                    File.Delete(_logPath);
                File.AppendAllText(_logPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                    + "  " + message + Environment.NewLine);
            }
            catch
            {
                // logging must never stop the keeper
            }
        }
    }
}
