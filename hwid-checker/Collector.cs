using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HwidChecker;

/// <summary>Reads hardware identifiers. Strictly read-only: WMI queries, registry reads and two read-only CLI calls.</summary>
public static class Collector
{
    public static readonly string[] Components = { "BIOS", "Motherboard", "CPU", "GPU", "Storage", "Network", "Displays", "System" };

    const string Cimv2 = @"root\CIMV2";

    /// <summary>Errors from the last scan: WMI class + error kind only (never values, names or paths).</summary>
    public static List<string> LastErrors = new();
    [ThreadStatic] static List<string> errors;
    static string lastNv, lastEk;
    static DateTime ekRead;

    public static List<HwItem> Collect()
    {
        errors = new List<string>();
        var items = new List<HwItem>();
        void Add(string comp, string group, string name, object val)
        {
            var s = val switch
            {
                null => null,
                string str => str,
                _ => Convert.ToString(val, CultureInfo.InvariantCulture)
            };
            s = s?.Trim();
            items.Add(new HwItem(comp, group, name, string.IsNullOrEmpty(s) ? "(empty)" : s));
        }

        // ================= BIOS =================
        foreach (var o in Query(Cimv2, "SELECT SMBIOSBIOSVersion, SerialNumber, ReleaseDate, Manufacturer, SMBIOSMajorVersion, SMBIOSMinorVersion FROM Win32_BIOS"))
        {
            Add("BIOS", "BIOS", "Version", o["SMBIOSBIOSVersion"]);
            Add("BIOS", "BIOS", "Serial number", o["SerialNumber"]);
            Add("BIOS", "BIOS", "Release date", WmiDate(o["ReleaseDate"]));
            Add("BIOS", "BIOS", "Vendor", o["Manufacturer"]);
            Add("BIOS", "BIOS", "SMBIOS version", o["SMBIOSMajorVersion"] == null ? null : $"{o["SMBIOSMajorVersion"]}.{o["SMBIOSMinorVersion"]}");
        }
        const string biosKey = @"HARDWARE\DESCRIPTION\System\BIOS";
        Add("BIOS", "BIOS (Registry)", "System manufacturer", Reg(biosKey, "SystemManufacturer"));
        Add("BIOS", "BIOS (Registry)", "System product", Reg(biosKey, "SystemProductName"));
        Add("BIOS", "BIOS (Registry)", "Baseboard manufacturer", Reg(biosKey, "BaseBoardManufacturer"));
        Add("BIOS", "BIOS (Registry)", "Baseboard product", Reg(biosKey, "BaseBoardProduct"));
        Add("BIOS", "BIOS (Registry)", "BIOS version", Reg(biosKey, "BIOSVersion"));
        Add("BIOS", "BIOS (Registry)", "BIOS vendor", Reg(biosKey, "BIOSVendor"));

        // ================= Motherboard =================
        string model = null;
        foreach (var o in Query(Cimv2, "SELECT Model FROM Win32_ComputerSystem")) model = o["Model"]?.ToString();
        foreach (var o in Query(Cimv2, "SELECT Manufacturer, Product, Model, SerialNumber, Version FROM Win32_BaseBoard"))
        {
            Add("Motherboard", "Baseboard", "Manufacturer", o["Manufacturer"]);
            Add("Motherboard", "Baseboard", "Product", o["Product"]);
            Add("Motherboard", "Baseboard", "Model", o["Model"] ?? model);
            Add("Motherboard", "Baseboard", "Serial number", o["SerialNumber"]);
            Add("Motherboard", "Baseboard", "Version", o["Version"]);
        }
        foreach (var o in Query(Cimv2, "SELECT ChassisTypes, Manufacturer, SerialNumber, SMBIOSAssetTag FROM Win32_SystemEnclosure"))
        {
            Add("Motherboard", "Chassis", "Type", ChassisType(o["ChassisTypes"]));
            Add("Motherboard", "Chassis", "Manufacturer", o["Manufacturer"]);
            Add("Motherboard", "Chassis", "Serial number", o["SerialNumber"]);
            Add("Motherboard", "Chassis", "Asset tag", o["SMBIOSAssetTag"]);
        }

        // ================= CPU =================
        int i = 0;
        foreach (var o in Query(Cimv2, "SELECT Name, ProcessorId, Manufacturer, SerialNumber, SocketDesignation, Architecture, NumberOfCores, NumberOfLogicalProcessors, L3CacheSize FROM Win32_Processor"))
        {
            var g = $"CPU {i}";
            Add("CPU", g, "Processor", o["Name"]);
            Add("CPU", g, "Processor ID", o["ProcessorId"]);
            Add("CPU", g, "Manufacturer", o["Manufacturer"]);
            Add("CPU", g, "Serial number", o["SerialNumber"]);
            Add("CPU", g, "Socket", o["SocketDesignation"]);
            var ag = i == 0 ? "Architecture" : $"CPU {i} architecture";
            Add("CPU", ag, "Architecture", Arch(o["Architecture"]));
            Add("CPU", ag, "Physical cores", o["NumberOfCores"]);
            Add("CPU", ag, "Logical processors", o["NumberOfLogicalProcessors"]);
            Add("CPU", ag, "L3 cache", o["L3CacheSize"] is null ? null : KbSize(Convert.ToInt64(o["L3CacheSize"])));
            i++;
        }

        // ================= GPU =================
        var drivers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in Query(Cimv2, "SELECT DeviceID, DriverProviderName FROM Win32_PnPSignedDriver WHERE DeviceClass='DISPLAY'"))
            if (o["DeviceID"] != null) drivers[o["DeviceID"].ToString()] = o["DriverProviderName"]?.ToString();
        var gpus = Query(Cimv2, "SELECT Name, AdapterCompatibility, PNPDeviceID, AdapterRAM, DriverVersion, DriverDate FROM Win32_VideoController").ToList();
        i = 0;
        foreach (var o in gpus)
        {
            var g = $"GPU {i}";
            var pnp = o["PNPDeviceID"]?.ToString() ?? "";
            Add("GPU", g, "Graphics card", o["Name"]);
            Add("GPU", g, "Manufacturer", o["AdapterCompatibility"]);
            Add("GPU", g, "Device ID", PnpPart(pnp, "DEV_"));
            Add("GPU", g, "Vendor ID", PnpPart(pnp, "VEN_"));
            Add("GPU", g, "Subsystem ID", PnpPart(pnp, "SUBSYS_"));
            Add("GPU", g, "Video memory", GpuMemory(o["Name"]?.ToString(), o["AdapterRAM"]));
            Add("GPU", g, "Instance ID", pnp);
            var dg = gpus.Count == 1 ? "Driver" : $"GPU {i} driver";
            Add("GPU", dg, "Driver version", o["DriverVersion"]);
            Add("GPU", dg, "Driver date", WmiDate(o["DriverDate"]));
            Add("GPU", dg, "Provider", drivers.TryGetValue(pnp, out var prov) ? prov : null);
            i++;
        }
        var nv = Run("nvidia-smi.exe", "--query-gpu=index,uuid --format=csv,noheader") is { Length: > 0 } nvNow ? lastNv = nvNow : lastNv; // a slow answer must not look like a removed GPU
        if (!string.IsNullOrWhiteSpace(nv))
            foreach (var line in nv.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = line.Split(',');
                if (p.Length == 2) Add("GPU", "NVIDIA", $"GPU {p[0].Trim()} UUID", p[1]);
            }

        // ================= Storage =================
        var media = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in Query(Cimv2, "SELECT Tag, SerialNumber FROM Win32_PhysicalMedia"))
            if (o["Tag"] != null) media[o["Tag"].ToString()] = o["SerialNumber"]?.ToString();
        var storage = new Dictionary<string, (string serial, string uid)>();
        foreach (var o in Query(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, SerialNumber, UniqueId FROM MSFT_PhysicalDisk"))
            if (o["DeviceId"] != null) storage[o["DeviceId"].ToString()] = (o["SerialNumber"]?.ToString(), o["UniqueId"]?.ToString());
        foreach (var o in Query(Cimv2, "SELECT Index, DeviceID, Model, SerialNumber, FirmwareRevision, InterfaceType, Size, Signature, PNPDeviceID FROM Win32_DiskDrive").OrderBy(o => Convert.ToInt32(o["Index"] ?? 0)))
        {
            var idx = o["Index"]?.ToString() ?? "?";
            var g = $"Disk {idx}";
            Add("Storage", g, "Model", o["Model"]);
            Add("Storage", g, "Serial number", o["SerialNumber"]);
            if (storage.TryGetValue(idx, out var st))
            {
                Add("Storage", g, "Storage serial", st.serial);
                Add("Storage", g, "Unique ID", st.uid);
            }
            if (o["DeviceID"] != null && media.TryGetValue(o["DeviceID"].ToString(), out var ms)) Add("Storage", g, "Media serial", ms);
            Add("Storage", g, "Firmware", o["FirmwareRevision"]);
            Add("Storage", g, "Interface", o["InterfaceType"]);
            Add("Storage", g, "Capacity", o["Size"] is null ? null : ByteSize(Convert.ToInt64(o["Size"])));
            Add("Storage", g, "Disk signature", o["Signature"]);
            Add("Storage", g, "Instance ID", o["PNPDeviceID"]);
        }
        foreach (var o in Query(Cimv2, "SELECT DeviceID, VolumeSerialNumber FROM Win32_LogicalDisk WHERE DriveType=3"))
            Add("Storage", "Volumes", $"{o["DeviceID"]} volume serial", o["VolumeSerialNumber"]);
        foreach (var o in Query(Cimv2, "SELECT DriveLetter, DeviceID FROM Win32_Volume WHERE DriveType=3"))
            if (o["DriveLetter"] != null) Add("Storage", "Volumes", $"{o["DriveLetter"]} volume GUID", o["DeviceID"]);

        // ================= Network =================
        var seenMacs = new HashSet<string>();
        var usedGroups = new HashSet<string>();
        string UniqueGroup(string n) { var g = string.IsNullOrWhiteSpace(n) ? "Adapter" : n.Trim(); var b = g; int k = 2; while (!usedGroups.Add(g)) g = $"{b} #{k++}"; return g; }
        foreach (var o in Query(Cimv2, "SELECT Name, MACAddress, GUID, PNPDeviceID, PhysicalAdapter, NetConnectionID FROM Win32_NetworkAdapter WHERE MACAddress IS NOT NULL"))
        {
            if (!(o["PhysicalAdapter"] is true) && o["NetConnectionID"] == null) continue;
            var g = UniqueGroup(o["Name"]?.ToString());
            var mac = o["MACAddress"]?.ToString();
            seenMacs.Add(mac?.Replace("-", ":").ToUpperInvariant() ?? "");
            Add("Network", g, "MAC address", mac);
            Add("Network", g, "Adapter GUID", o["GUID"]);
            Add("Network", g, "Instance ID", o["PNPDeviceID"]);
        }
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var bytes = nic.GetPhysicalAddress().GetAddressBytes();
                if (bytes.Length == 0) continue;
                var mac = string.Join(":", bytes.Select(b => b.ToString("X2")));
                if (seenMacs.Contains(mac)) continue;
                seenMacs.Add(mac);
                var g = UniqueGroup(nic.Description);
                Add("Network", g, "MAC address", mac);
                Add("Network", g, "Adapter GUID", nic.Id);
            }
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var gw in nic.GetIPProperties().GatewayAddresses)
                    if (gw.Address.AddressFamily == AddressFamily.InterNetwork && !gw.Address.Equals(IPAddress.Any))
                        Add("Network", "Default gateway", $"Router MAC ({gw.Address})", GatewayMac(gw.Address));
            }
        }
        catch { }

        // ================= Displays =================
        i = 0;
        var usedDisplay = new HashSet<string>();
        foreach (var o in Query(@"root\WMI", "SELECT InstanceName, SerialNumberID, ManufacturerName, ProductCodeID, UserFriendlyName, WeekOfManufacture, YearOfManufacture FROM WmiMonitorID"))
        {
            var name = Decode(o["UserFriendlyName"]);
            var g = string.IsNullOrEmpty(name) ? $"Display {i}" : name;
            var b = g; int k = 2; while (!usedDisplay.Add(g)) g = $"{b} #{k++}";
            Add("Displays", g, "Manufacturer", Decode(o["ManufacturerName"]));
            Add("Displays", g, "Product code", Decode(o["ProductCodeID"]));
            Add("Displays", g, "Serial number", Decode(o["SerialNumberID"]));
            var wk = o["WeekOfManufacture"]; var yr = o["YearOfManufacture"];
            Add("Displays", g, "Manufactured", yr == null ? null : (wk != null && Convert.ToInt32(wk) > 0 && Convert.ToInt32(wk) < 54 ? $"Week {wk}, {yr}" : yr.ToString()));
            Add("Displays", g, "Instance ID", o["InstanceName"]);
            i++;
        }

        // ================= System =================
        foreach (var o in Query(Cimv2, "SELECT UUID, IdentifyingNumber, Name, Vendor FROM Win32_ComputerSystemProduct"))
        {
            Add("System", "SMBIOS", "System UUID", o["UUID"]);
            Add("System", "SMBIOS", "Product serial", o["IdentifyingNumber"]);
            Add("System", "SMBIOS", "Product name", o["Name"]);
            Add("System", "SMBIOS", "Vendor", o["Vendor"]);
        }

        // ---- Security: Secure Boot + TPM 2.0 status ----
        var fw = FirmwareType();
        Add("System", "Security", "Boot mode", fw);
        var sb = Reg(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
        Add("System", "Security", "Secure Boot", fw == "Legacy BIOS" ? "Not supported (Legacy BIOS)" : sb is int sbv ? (sbv == 1 ? "Enabled" : "Disabled") : "Unknown");
        string tpmVer = null; bool? tpmOn = null, tpmAct = null;
        foreach (var o in Query(@"root\CIMV2\Security\MicrosoftTpm", "SELECT SpecVersion, IsEnabled_InitialValue, IsActivated_InitialValue FROM Win32_Tpm"))
        {
            tpmVer = o["SpecVersion"]?.ToString().Split(',')[0].Trim();
            tpmOn = o["IsEnabled_InitialValue"] as bool?;
            tpmAct = o["IsActivated_InitialValue"] as bool?;
        }
        string tpm2 = tpmVer == null ? "Not found or turned off in firmware"
            : !tpmVer.StartsWith("2") ? $"Not available (TPM {tpmVer} only)"
            : tpmOn == false ? "Disabled" : tpmAct == false ? "Enabled, not activated" : "Enabled";
        Add("System", "Security", "TPM 2.0", tpm2);
        Add("System", "Security", "TPM version", tpmVer ?? "None");
        Add("System", "Windows", "MachineGuid", Reg(@"SOFTWARE\Microsoft\Cryptography", "MachineGuid"));
        Add("System", "Windows", "HwProfileGuid", Reg(@"SYSTEM\CurrentControlSet\Control\IDConfigDB\Hardware Profiles\0001", "HwProfileGuid"));
        Add("System", "Windows", "SQM MachineId", Reg(@"SOFTWARE\Microsoft\SQMClient", "MachineId"));
        Add("System", "Windows", "ComputerHardwareId", Reg(@"SYSTEM\CurrentControlSet\Control\SystemInformation", "ComputerHardwareId"));
        Add("System", "Windows", "Product ID", Reg(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductId"));
        Add("System", "Windows", "Install date", UnixDate(Reg(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "InstallDate")));
        Add("System", "Windows", "Build GUID", Reg(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "BuildGUID"));
        Add("System", "Windows", "Computer name", Environment.MachineName);
        foreach (var o in Query(Cimv2, "SELECT SerialNumber FROM Win32_OperatingSystem"))
            Add("System", "Windows", "OS serial", o["SerialNumber"]);

        foreach (var o in Query(Cimv2, "SELECT DeviceLocator, BankLabel, SerialNumber, PartNumber, Manufacturer, Capacity FROM Win32_PhysicalMemory"))
        {
            var slot = $"{o["BankLabel"]} {o["DeviceLocator"]}".Trim();
            var g = $"Memory · {(slot.Length == 0 ? "slot" : slot)}";
            Add("System", g, "Serial number", o["SerialNumber"]);
            Add("System", g, "Part number", o["PartNumber"]);
            Add("System", g, "Manufacturer", o["Manufacturer"]);
            Add("System", g, "Capacity", o["Capacity"] is null ? null : ByteSize(Convert.ToInt64(o["Capacity"])));
        }

        foreach (var o in Query(@"root\CIMV2\Security\MicrosoftTpm", "SELECT ManufacturerIdTxt, ManufacturerVersion, SpecVersion FROM Win32_Tpm"))
        {
            Add("System", "TPM", "Manufacturer", o["ManufacturerIdTxt"]);
            Add("System", "TPM", "Firmware version", o["ManufacturerVersion"]);
            Add("System", "TPM", "Spec version", o["SpecVersion"]);
        }
        // starting PowerShell is slow and this key can't change while Windows is running, so it isn't read on every scan
        if (DateTime.UtcNow - ekRead > TimeSpan.FromMinutes(30))
        {
            ekRead = DateTime.UtcNow;
            lastEk = Run("powershell.exe", "-NoProfile -NonInteractive -Command \"(Get-TpmEndorsementKeyInfo -HashAlgorithm Sha256).PublicKeyHash\"") is { Length: > 0 } ekNow ? ekNow : lastEk;
        }
        var ek = lastEk;
        if (!string.IsNullOrWhiteSpace(ek) && !ek.Contains("Exception") && !ek.Contains("not recognized"))
            Add("System", "TPM", "Endorsement key hash", ek);

        LastErrors = errors;
        return items;
    }

    // ---------------- formatting ----------------
    static string WmiDate(object v)
    {
        var s = v?.ToString();
        if (string.IsNullOrEmpty(s) || s.Length < 8) return s;
        return DateTime.TryParseExact(s[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : s;
    }

    static string UnixDate(object v)
    {
        if (v == null) return null;
        try { return DateTimeOffset.FromUnixTimeSeconds(Convert.ToInt64(v)).LocalDateTime.ToString("MMM d, yyyy HH:mm", CultureInfo.InvariantCulture); }
        catch { return v.ToString(); }
    }

    static string KbSize(long kb) => kb >= 1024 && kb % 1024 == 0 ? $"{kb / 1024} MB" : $"{kb} KB";

    static string ByteSize(long b)
    {
        if (b <= 0) return null;
        double gb = b / 1073741824.0;
        if (gb >= 1000) return $"{b / 1e12:0.##} TB";
        if (gb >= 1) return $"{Math.Round(gb):0} GB";
        return $"{b / 1048576.0:0} MB";
    }

    static string Arch(object a) => a == null ? null : Convert.ToInt32(a) switch
    {
        0 => "x86", 5 => "ARM", 6 => "ia64", 9 => "x64", 12 => "ARM64", var n => n.ToString()
    };

    static string ChassisType(object v)
    {
        if (v is not ushort[] arr || arr.Length == 0) return null;
        return arr[0] switch
        {
            1 => "Other", 2 => "Unknown", 3 => "Desktop", 4 => "Low profile desktop", 5 => "Pizza box", 6 => "Mini tower", 7 => "Tower",
            8 => "Portable", 9 => "Laptop", 10 => "Notebook", 11 => "Handheld", 12 => "Docking station", 13 => "All in one", 14 => "Sub notebook",
            15 => "Space-saving", 16 => "Lunch box", 17 => "Main server chassis", 23 => "Rack mount", 24 => "Sealed-case PC", 30 => "Tablet",
            31 => "Convertible", 32 => "Detachable", 35 => "Mini PC", 36 => "Stick PC", var n => $"Type {n}"
        };
    }

    static string PnpPart(string pnp, string tag)
    {
        var i = pnp.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        var s = pnp[(i + tag.Length)..];
        var end = s.IndexOfAny(new[] { '&', '\\' });
        return end < 0 ? s : s[..end];
    }

    static string GpuMemory(string name, object adapterRam)
    {
        // AdapterRAM is a 32-bit field (caps at 4 GB); the display class key holds the real 64-bit size.
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls != null && name != null)
                foreach (var sub in cls.GetSubKeyNames())
                {
                    using var k = cls.OpenSubKey(sub);
                    if (k?.GetValue("DriverDesc")?.ToString() != name) continue;
                    var q = k.GetValue("HardwareInformation.qwMemorySize");
                    if (q is long l && l > 0) return ByteSize(l);
                    if (q is byte[] bb && bb.Length >= 8) return ByteSize(BitConverter.ToInt64(bb, 0));
                }
        }
        catch { }
        return adapterRam == null ? null : ByteSize(Convert.ToInt64(adapterRam));
    }

    // ---------------- low level ----------------
    static IEnumerable<ManagementBaseObject> Query(string scope, string wql)
    {
        var list = new List<ManagementBaseObject>();
        try
        {
            using var s = new ManagementObjectSearcher(scope, wql);
            s.Options.Timeout = TimeSpan.FromSeconds(10);
            foreach (var o in s.Get()) list.Add(o);
        }
        catch (Exception ex)
        {
            var from = wql.IndexOf(" FROM ", StringComparison.OrdinalIgnoreCase);
            var cls = from < 0 ? "query" : wql[(from + 6)..].Split(' ')[0];
            var kind = ex is ManagementException me ? me.ErrorCode.ToString() : ex.GetType().Name;
            errors?.Add($"{cls}: {kind}");
        }
        return list;
    }

    static object Reg(string path, string name)
    {
        try
        {
            using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(path);
            var v = k?.GetValue(name);
            return v is byte[] b ? BitConverter.ToString(b) : v;
        }
        catch { return null; }
    }

    static string Decode(object arr)
    {
        if (arr is ushort[] u) return new string(u.TakeWhile(c => c != 0).Select(c => (char)c).ToArray());
        return arr?.ToString();
    }

    static string Run(string exe, string args)
    {
        try
        {
            var psi = new ProcessStartInfo(WinTool.Path(exe), args)
            {
                RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return null; }
            return output.Result.Trim();
        }
        catch { return null; }
    }

    [DllImport("kernel32.dll")]
    static extern bool GetFirmwareType(out uint type);

    static string FirmwareType()
    {
        try { if (GetFirmwareType(out var t)) return t == 2 ? "UEFI" : t == 1 ? "Legacy BIOS" : "Unknown"; } catch { }
        return Reg(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") != null ? "UEFI" : "Unknown";
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    static extern int SendARP(uint destIp, uint srcIp, byte[] mac, ref int len);

    static string GatewayMac(IPAddress ip)
    {
        try
        {
            var mac = new byte[6]; int len = 6;
            if (SendARP(BitConverter.ToUInt32(ip.GetAddressBytes(), 0), 0, mac, ref len) != 0) return null;
            return string.Join(":", mac.Take(len).Select(b => b.ToString("X2")));
        }
        catch { return null; }
    }
}
