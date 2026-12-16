using System.Diagnostics;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HwidChecker;

public record HwItem(string Category, string Name, string Value)
{
    public string Key => Category + " | " + Name;
}

public static class Collector
{
    const string Cimv2 = @"root\CIMV2";

    public static List<HwItem> Collect()
    {
        var items = new List<HwItem>();
        void Add(string cat, string name, object val)
        {
            var s = val?.ToString()?.Trim();
            items.Add(new HwItem(cat, name, string.IsNullOrEmpty(s) ? "(empty)" : s));
        }

        // ---- System / SMBIOS ----
        foreach (var o in Query(Cimv2, "SELECT UUID, IdentifyingNumber, Name, Vendor FROM Win32_ComputerSystemProduct"))
        {
            Add("System", "SMBIOS UUID", o["UUID"]);
            Add("System", "Product Serial", o["IdentifyingNumber"]);
            Add("System", "Product Name", o["Name"]);
            Add("System", "Vendor", o["Vendor"]);
        }
        foreach (var o in Query(Cimv2, "SELECT SerialNumber, SMBIOSAssetTag, Manufacturer FROM Win32_SystemEnclosure"))
        {
            Add("System", "Chassis Serial", o["SerialNumber"]);
            Add("System", "Chassis Asset Tag", o["SMBIOSAssetTag"]);
            Add("System", "Chassis Manufacturer", o["Manufacturer"]);
        }

        // ---- Motherboard ----
        foreach (var o in Query(Cimv2, "SELECT SerialNumber, Manufacturer, Product, Version FROM Win32_BaseBoard"))
        {
            Add("Motherboard", "Serial", o["SerialNumber"]);
            Add("Motherboard", "Manufacturer", o["Manufacturer"]);
            Add("Motherboard", "Product", o["Product"]);
            Add("Motherboard", "Version", o["Version"]);
        }

        // ---- BIOS ----
        foreach (var o in Query(Cimv2, "SELECT SerialNumber, Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
        {
            Add("BIOS", "Serial", o["SerialNumber"]);
            Add("BIOS", "Manufacturer", o["Manufacturer"]);
            Add("BIOS", "Version", o["SMBIOSBIOSVersion"]);
            Add("BIOS", "Release Date", o["ReleaseDate"]);
        }
        var biosKey = @"HARDWARE\DESCRIPTION\System\BIOS";
        foreach (var v in new[] { "SystemManufacturer", "SystemProductName", "BaseBoardManufacturer", "BaseBoardProduct", "BIOSVendor", "BIOSVersion" })
            Add("BIOS (Registry)", v, Reg(biosKey, v));

        // ---- CPU ----
        int i = 0;
        foreach (var o in Query(Cimv2, "SELECT ProcessorId, Name, SerialNumber FROM Win32_Processor"))
        {
            Add("CPU", $"CPU{i} ProcessorId", o["ProcessorId"]);
            Add("CPU", $"CPU{i} Name", o["Name"]);
            Add("CPU", $"CPU{i} Serial", o["SerialNumber"]);
            i++;
        }

        // ---- Disks ----
        foreach (var o in Query(Cimv2, "SELECT Index, Model, SerialNumber, PNPDeviceID, Signature FROM Win32_DiskDrive"))
        {
            var idx = o["Index"];
            Add("Disk", $"Disk {idx} Model", o["Model"]);
            Add("Disk", $"Disk {idx} Serial", o["SerialNumber"]);
            Add("Disk", $"Disk {idx} PNP ID", o["PNPDeviceID"]);
            Add("Disk", $"Disk {idx} Signature", o["Signature"]);
        }
        foreach (var o in Query(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, SerialNumber, UniqueId, FriendlyName FROM MSFT_PhysicalDisk"))
        {
            var id = o["DeviceId"];
            Add("Disk (Storage)", $"Disk {id} Serial", o["SerialNumber"]);
            Add("Disk (Storage)", $"Disk {id} UniqueId", o["UniqueId"]);
        }
        foreach (var o in Query(Cimv2, "SELECT Tag, SerialNumber FROM Win32_PhysicalMedia"))
            Add("Disk (Media)", $"{o["Tag"]} Serial", o["SerialNumber"]);

        // ---- Volumes ----
        foreach (var o in Query(Cimv2, "SELECT DeviceID, VolumeSerialNumber FROM Win32_LogicalDisk WHERE DriveType=3"))
            Add("Volume", $"{o["DeviceID"]} Volume Serial", o["VolumeSerialNumber"]);
        foreach (var o in Query(Cimv2, "SELECT DriveLetter, DeviceID FROM Win32_Volume WHERE DriveType=3"))
            if (o["DriveLetter"] != null) Add("Volume", $"{o["DriveLetter"]} Volume GUID", o["DeviceID"]);

        // ---- Network ----
        foreach (var o in Query(Cimv2, "SELECT Name, MACAddress, PNPDeviceID, GUID FROM Win32_NetworkAdapter WHERE PhysicalAdapter=TRUE"))
        {
            var n = o["Name"];
            Add("Network", $"{n} MAC", o["MACAddress"]);
            Add("Network", $"{n} GUID", o["GUID"]);
        }
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var mac = string.Join(":", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")));
                if (mac.Length == 0) continue;
                Add("Network (Live)", $"{nic.Description} MAC", mac);
                foreach (var gw in nic.GetIPProperties().GatewayAddresses)
                    if (gw.Address.AddressFamily == AddressFamily.InterNetwork && !gw.Address.Equals(IPAddress.Any))
                        Add("Network (Live)", $"Gateway {gw.Address} MAC", GatewayMac(gw.Address));
            }
        }
        catch { }

        // ---- GPU ----
        i = 0;
        foreach (var o in Query(Cimv2, "SELECT Name, PNPDeviceID FROM Win32_VideoController"))
        {
            Add("GPU", $"GPU{i} Name", o["Name"]);
            Add("GPU", $"GPU{i} PNP ID", o["PNPDeviceID"]);
            i++;
        }
        var nv = Run("nvidia-smi", "--query-gpu=index,uuid --format=csv,noheader");
        if (!string.IsNullOrWhiteSpace(nv))
            foreach (var line in nv.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = line.Split(',');
                if (p.Length == 2) Add("GPU", $"NVIDIA GPU{p[0].Trim()} UUID", p[1]);
            }

        // ---- RAM ----
        foreach (var o in Query(Cimv2, "SELECT DeviceLocator, BankLabel, SerialNumber, PartNumber, Manufacturer FROM Win32_PhysicalMemory"))
        {
            var slot = $"{o["BankLabel"]} {o["DeviceLocator"]}".Trim();
            Add("RAM", $"{slot} Serial", o["SerialNumber"]);
            Add("RAM", $"{slot} Part#", o["PartNumber"]);
        }

        // ---- Monitors ----
        foreach (var o in Query(@"root\WMI", "SELECT InstanceName, SerialNumberID, ManufacturerName, UserFriendlyName FROM WmiMonitorID"))
        {
            var name = Decode(o["UserFriendlyName"]);
            var inst = o["InstanceName"]?.ToString() ?? "";
            var label = string.IsNullOrEmpty(name) ? inst : $"{name} ({inst.Split('\\').ElementAtOrDefault(1)})";
            Add("Monitor", $"{label} Serial", Decode(o["SerialNumberID"]));
        }

        // ---- TPM ----
        foreach (var o in Query(@"root\CIMV2\Security\MicrosoftTpm", "SELECT ManufacturerIdTxt, ManufacturerVersion, SpecVersion, IsEnabled_InitialValue FROM Win32_Tpm"))
        {
            Add("TPM", "Manufacturer", o["ManufacturerIdTxt"]);
            Add("TPM", "Firmware Version", o["ManufacturerVersion"]);
            Add("TPM", "Spec Version", o["SpecVersion"]);
        }
        var ek = Run("powershell", "-NoProfile -NonInteractive -Command \"(Get-TpmEndorsementKeyInfo -HashAlgorithm Sha256).PublicKeyHash\"");
        if (!string.IsNullOrWhiteSpace(ek) && !ek.Contains("Exception") && !ek.Contains("not recognized"))
            Add("TPM", "Endorsement Key Hash (SHA256)", ek);

        // ---- Windows / Registry IDs ----
        Add("Windows", "MachineGuid", Reg(@"SOFTWARE\Microsoft\Cryptography", "MachineGuid"));
        Add("Windows", "HwProfileGuid", Reg(@"SYSTEM\CurrentControlSet\Control\IDConfigDB\Hardware Profiles\0001", "HwProfileGuid"));
        Add("Windows", "SQM MachineId", Reg(@"SOFTWARE\Microsoft\SQMClient", "MachineId"));
        Add("Windows", "ComputerHardwareId", Reg(@"SYSTEM\CurrentControlSet\Control\SystemInformation", "ComputerHardwareId"));
        Add("Windows", "ProductId", Reg(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductId"));
        Add("Windows", "InstallDate", Reg(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "InstallDate"));
        Add("Windows", "BuildGUID", Reg(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "BuildGUID"));
        Add("Windows", "Computer Name", Environment.MachineName);
        foreach (var o in Query(Cimv2, "SELECT SerialNumber FROM Win32_OperatingSystem"))
            Add("Windows", "OS Serial", o["SerialNumber"]);

        return items;
    }

    // ---------- helpers ----------
    static IEnumerable<ManagementBaseObject> Query(string scope, string wql)
    {
        var list = new List<ManagementBaseObject>();
        try
        {
            using var s = new ManagementObjectSearcher(scope, wql);
            s.Options.Timeout = TimeSpan.FromSeconds(10);
            foreach (var o in s.Get()) list.Add(o);
        }
        catch { }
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
            var psi = new ProcessStartInfo(exe, args)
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
