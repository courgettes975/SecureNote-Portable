using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace SecureNote.Hardware.Windows;

/// <summary>A FIDO security key currently plugged in over USB (HID usage page 0xF1D0).</summary>
public sealed record UsbSecurityKey(string VendorId, string ProductId, string Manufacturer, string DeviceDescription)
{
    public string Id => $"USB {VendorId}:{ProductId}";
}

/// <summary>
/// Lists FIDO HID devices by reading their Plug-and-Play hardware ids (SetupAPI). This only reads device
/// properties — the device itself is never opened — so it works without administrator rights.
/// It sees USB keys only: NFC and Bluetooth authenticators are not HID devices of this kind.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class UsbSecurityKeyScanner
{
    private const uint DigcfPresent = 0x02, DigcfAllClasses = 0x04;
    private const uint SpdrpDeviceDesc = 0x00, SpdrpHardwareId = 0x01;
    private const string FidoUsageMarker = "HID_DEVICE_UP:F1D0_U:0001";
    private static readonly nint InvalidHandle = -1;

    /// <summary>USB vendor ids assigned by USB-IF (public registry).</summary>
    private static readonly Dictionary<string, string> s_vendors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["096E"] = "FEITIAN Technologies",
        ["1050"] = "Yubico",
        ["18D1"] = "Google",
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevinfoData
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public nint Reserved;
    }

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint SetupDiGetClassDevs(nint classGuid, string? enumerator, nint hwndParent, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiEnumDeviceInfo(nint deviceInfoSet, uint memberIndex, ref SpDevinfoData deviceInfoData);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetupDiGetDeviceRegistryProperty(nint deviceInfoSet, ref SpDevinfoData deviceInfoData, uint property,
        out uint propertyRegDataType, byte* propertyBuffer, uint propertyBufferSize, out uint requiredSize);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);

    [GeneratedRegex(@"VID_(?<vid>[0-9A-F]{4})&PID_(?<pid>[0-9A-F]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex VidPidRegex();

    /// <summary>Returns the plugged USB FIDO keys; an empty list when none (or when enumeration is unavailable).</summary>
    public static IReadOnlyList<UsbSecurityKey> Scan()
    {
        var keys = new List<UsbSecurityKey>();
        nint set;
        try
        {
            set = SetupDiGetClassDevs(0, "HID", 0, DigcfPresent | DigcfAllClasses);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return keys;
        }
        if (set == InvalidHandle || set == 0) return keys;
        try
        {
            var data = new SpDevinfoData { cbSize = (uint)Marshal.SizeOf<SpDevinfoData>() };
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
            {
                var hardwareIds = ReadProperty(set, ref data, SpdrpHardwareId);
                if (!hardwareIds.Any(h => h.Contains(FidoUsageMarker, StringComparison.OrdinalIgnoreCase))) continue;
                string vid = "????", pid = "????";
                foreach (var h in hardwareIds)
                {
                    var m = VidPidRegex().Match(h);
                    if (!m.Success) continue;
                    vid = m.Groups["vid"].Value.ToUpperInvariant();
                    pid = m.Groups["pid"].Value.ToUpperInvariant();
                    break;
                }
                var description = ReadProperty(set, ref data, SpdrpDeviceDesc).FirstOrDefault() ?? "";
                var maker = s_vendors.TryGetValue(vid, out var name) ? name : string.Create(CultureInfo.InvariantCulture, $"Fabricant USB {vid}");
                var key = new UsbSecurityKey(vid, pid, maker, description);
                if (!keys.Contains(key)) keys.Add(key);
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return keys;
    }

    /// <summary>Reads a REG_SZ / REG_MULTI_SZ device property as a list of strings.</summary>
    private static unsafe List<string> ReadProperty(nint set, ref SpDevinfoData data, uint property)
    {
        var result = new List<string>();
        var buffer = new byte[4096];
        fixed (byte* p = buffer)
        {
            if (!SetupDiGetDeviceRegistryProperty(set, ref data, property, out _, p, (uint)buffer.Length, out uint required)) return result;
            int chars = (int)Math.Min(required, (uint)buffer.Length) / 2;
            var text = new string((char*)p, 0, chars);
            foreach (var part in text.Split('\0', StringSplitOptions.RemoveEmptyEntries)) result.Add(part);
        }
        return result;
    }
}
