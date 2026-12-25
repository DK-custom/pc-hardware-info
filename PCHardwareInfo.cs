// Просмотр железа ПК. Только чтение: WMI/SMBIOS, реестр, powercfg. C# 5 (csc из .NET Framework).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;
using Microsoft.Win32;

[assembly: AssemblyTitle("PC Hardware Info")]
[assembly: AssemblyProduct("PC Hardware Info")]
[assembly: AssemblyVersion("1.1.1.0")]

namespace PCHardwareInfo
{
    public class Item
    {
        public string Title;
        public List<KeyValuePair<string, string>> Props = new List<KeyValuePair<string, string>>();
        public Item(string title) { Title = title; }

        // Пустое значение пропускаем: чего Windows не знает, то не показываем.
        public Item Add(string name, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) Props.Add(new KeyValuePair<string, string>(name, value.Trim()));
            return this;
        }
        // Серийный номер показываем всегда, даже если его нет.
        public Item Serial(string name, string value) { return Add(name, Clean.Serial(value) ?? "не указан"); }
    }

    public class Section
    {
        public string Title;
        public List<Item> Items = new List<Item>();
    }

    // Чистые преобразования, покрыты test.ps1
    public static class Clean
    {
        static readonly string[] Junk = {
            "to be filled by o.e.m.", "to be filled by oem", "default string", "none", "not specified", "not applicable",
            "not available", "n/a", "unknown", "undefined", "o.e.m.", "oem", "invalid", "empty", "system serial number",
            "base board serial number", "system manufacturer", "system product name", "system version",
            "base board manufacturer", "base board product name", "base board version", "x.x", "sernum0", "sernum1", "sernum2", "sernum3" };

        public static string Text(string s)
        {
            if (s == null) return null;
            s = s.Replace("\0", "").Trim();
            return s.Length == 0 || Junk.Contains(s.ToLowerInvariant()) ? null : s;
        }

        public static string Serial(string s)
        {
            s = Text(s);
            return s == null || Regex.IsMatch(s, @"^(0+|[Ff]{4,}|[.\-_ ]+|0?123456789\w*)$") ? null : s;
        }

        // NVMe: Windows дописывает к номеру контроллера "   _0000"
        public static string AdapterSerial(string s)
        {
            return s == null ? null : Serial(Regex.Replace(s, @"\s*_[0-9A-Fa-f]{4}$", ""));
        }

        public static bool IsNvmeId(string s)
        {
            return s != null && Regex.IsMatch(s.Trim(), @"^([0-9A-Fa-f]{4}_)+[0-9A-Fa-f]{4}\.?$");
        }

        // Ключ: (номер банка JEP106 с нуля) * 256 + код производителя
        static readonly Dictionary<int, string> Jedec = new Dictionary<int, string> {
            {0x00CE,"Samsung"}, {0x00AD,"SK hynix"}, {0x002C,"Micron"}, {0x0198,"Kingston"}, {0x029E,"Corsair"},
            {0x030B,"Nanya"}, {0x04CB,"ADATA"}, {0x04CD,"G.Skill"}, {0x04EF,"Team Group"}, {0x0443,"Ramaxel"},
            {0x059B,"Crucial"}, {0x0502,"Patriot"} };

        public static string MemoryVendor(string s)
        {
            s = Text(s);
            if (s == null) return null;
            s = Vendor(s);
            string hex = Regex.Replace(s, "^0x", "", RegexOptions.IgnoreCase);
            if (hex.Length < 4 || hex.Length % 2 != 0 || !Regex.IsMatch(hex, "^[0-9A-Fa-f]+$")) return s;
            var b = Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToInt32(hex.Substring(i * 2, 2), 16)).ToArray();
            string name;
            int cont = b.TakeWhile(x => x == 0x7F).Count();               // 7F7F9E00… — старая запись
            if (cont > 0 && cont < b.Length && Jedec.TryGetValue(cont * 256 + b[cont], out name)) return name;
            if (Jedec.TryGetValue((b[0] & 0x7F) * 256 + b[1], out name)) return name;  // 80CE — банк с битом чётности
            if (b[1] == 0 && Jedec.TryGetValue(b[0], out name)) return name;           // CE00…
            return "код JEDEC " + s;
        }

        static readonly string[,] DiskVendors = {
            {"SK ?hynix|HFS|HFM","SK hynix"}, {"Samsung|MZ[A-Z0-9]","Samsung"}, {"WDC|WD[ _S0-9]|Western Digital","Western Digital"},
            {"SanDisk","SanDisk"}, {"Kingston","Kingston"}, {"Crucial|CT[0-9]+","Crucial"}, {"Micron|MTFD","Micron"}, {"Intel|SSDPE","Intel"},
            {"Solidigm","Solidigm"}, {"KIOXIA|KBG|KXG","KIOXIA"}, {"Toshiba|THNS","Toshiba"}, {"Seagate|ST[0-9]{3,}","Seagate"},
            {"HGST","HGST"}, {"Hitachi","Hitachi"}, {"ADATA|XPG","ADATA"}, {"Patriot","Patriot"}, {"Netac","Netac"}, {"Apacer","Apacer"},
            {"Lexar","Lexar"}, {"Transcend|TS[0-9]+G","Transcend"}, {"Corsair","Corsair"}, {"Phison","Phison"}, {"UMIS","UMIS"} };

        public static string DiskVendor(string model)
        {
            if (model == null) return null;
            for (int i = 0; i < DiskVendors.GetLength(0); i++)
                if (Regex.IsMatch(model.Trim(), "^(NVMe )?(" + DiskVendors[i, 0] + ")", RegexOptions.IgnoreCase)) return DiskVendors[i, 1];
            return null;
        }

        static readonly Dictionary<string, string> PciVendors = new Dictionary<string, string> {
            {"8086","Intel"}, {"10DE","NVIDIA"}, {"1002","AMD"}, {"1022","AMD"}, {"1043","ASUS"}, {"1462","MSI"}, {"1458","Gigabyte"},
            {"17AA","Lenovo"}, {"1028","Dell"}, {"103C","HP"}, {"1025","Acer"}, {"3842","EVGA"}, {"19DA","Zotac"}, {"1569","Palit"},
            {"10B0","Gainward"}, {"196E","PNY"}, {"1DA2","Sapphire"}, {"148C","PowerColor"}, {"1682","XFX"}, {"1849","ASRock"},
            {"1B4C","KFA2/Galax"}, {"7377","Colorful"}, {"144D","Samsung"}, {"1414","Microsoft"}, {"106B","Apple"} };

        // Производитель платы — последние 4 знака SUBSYS
        public static string BoardVendor(string pnp)
        {
            var m = Regex.Match(pnp ?? "", @"SUBSYS_[0-9A-F]{4}([0-9A-F]{4})", RegexOptions.IgnoreCase);
            if (!m.Success || m.Groups[1].Value == "0000") return null;
            string id = m.Groups[1].Value.ToUpperInvariant(), name;
            return PciVendors.TryGetValue(id, out name) ? name : "PCI ID " + id;
        }

        static readonly Dictionary<string, string> MonitorVendors = new Dictionary<string, string> {
            {"LEN","Lenovo"}, {"DEL","Dell"}, {"SAM","Samsung"}, {"SEC","Samsung"}, {"SDC","Samsung Display"}, {"GSM","LG"}, {"LGD","LG Display"},
            {"AUO","AU Optronics"}, {"BOE","BOE"}, {"CMN","Innolux"}, {"IVO","InfoVision"}, {"SHP","Sharp"}, {"ACR","Acer"}, {"AUS","ASUS"},
            {"ACI","ASUS"}, {"BNQ","BenQ"}, {"AOC","AOC"}, {"PHL","Philips"}, {"HWP","HP"}, {"HPN","HP"}, {"MSI","MSI"}, {"GBT","Gigabyte"},
            {"VSC","ViewSonic"}, {"IVM","iiyama"}, {"ENC","EIZO"}, {"SNY","Sony"}, {"XMI","Xiaomi"}, {"HUA","Huawei"}, {"APP","Apple"},
            {"CSO","CSOT"}, {"TMX","Tianma"}, {"NEC","NEC"} };

        public static string MonitorVendor(string code)
        {
            string name;
            return code != null && MonitorVendors.TryGetValue(code, out name) ? name : code;
        }

        // Диски маркируют десятичными ГБ/ТБ, двоичный объём подписываем ГиБ/ТиБ
        public static string DiskSize(ulong bytes)
        {
            if (bytes == 0) return null;
            double gb = bytes / 1e9, gib = bytes / 1073741824.0;
            Func<double, string> t = v => v.ToString("0.##", CultureInfo.CurrentCulture);
            return (gb >= 999.5 ? t(gb / 1000) + " ТБ" : Number(Math.Round(gb, gb < 10 ? 1 : 0)) + " ГБ")
                + " (" + (gib >= 1024 ? t(gib / 1024) + " ТиБ" : Number(gib) + " ГиБ") + ")";
        }

        // Windows отдаёт мВт·ч, на самих батареях пишут Вт·ч
        public static string WattHours(ulong mwh) { return mwh == 0 ? null : (mwh / 1000.0).ToString("0.0", CultureInfo.CurrentCulture) + " Вт·ч"; }

        // Объём ОЗУ и видеопамяти: по традиции (JEDEC) «ГБ» здесь — 1024³ байт
        public static string Gib(ulong bytes) { return Number(bytes / 1073741824.0) + " ГБ"; }

        // Разделитель тысяч только от 10 000: «5600», но «52 500»
        public static string Number(double v)
        {
            return v.ToString(v >= 10000 ? "#,0" : "0.#", CultureInfo.CurrentCulture);
        }

        // «Intel(R) Core(TM) Ultra 7» -> «Intel Core Ultra 7», «(1.21 )» -> «(1.21)»
        public static string Name(string s)
        {
            s = Text(s);
            if (s == null) return null;
            s = Regex.Replace(s, @"\((R|TM|C)\)|[®™©]", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+CPU\s+@.*$|\s+\d+-Core Processor$", "");
            s = Regex.Replace(s, @"(?<=\w)\(", " (");
            s = Regex.Replace(s, @"\s+", " ");
            return Text(s.Replace("( ", "(").Replace(" )", ")"));
        }

        static readonly string[,] Vendors = {
            {"Lenovo","Lenovo"}, {"Intel|GenuineIntel","Intel"}, {"AuthenticAMD|AMD|Advanced Micro Devices|ATI Technologies","AMD"},
            {"NVIDIA","NVIDIA"}, {"ASUS|ASUSTeK","ASUS"}, {"Micro-Star|MSI","MSI"}, {"Gigabyte","Gigabyte"}, {"ASRock","ASRock"},
            {"Dell","Dell"}, {"HP|Hewlett-Packard","HP"}, {"Acer","Acer"}, {"Samsung","Samsung"}, {"SK ?hynix|Hynix|Hyundai","SK hynix"},
            {"Micron","Micron"}, {"Kingston","Kingston"}, {"Realtek","Realtek"}, {"Qualcomm","Qualcomm"}, {"MediaTek","MediaTek"},
            {"Broadcom","Broadcom"}, {"American Megatrends","AMI"}, {"Microsoft|Майкрософт","Microsoft"} };

        public static string Vendor(string s)
        {
            s = Name(s);
            if (s == null) return null;
            for (int i = 0; i < Vendors.GetLength(0); i++)
                if (Regex.IsMatch(s, "^(" + Vendors[i, 0] + @")\b", RegexOptions.IgnoreCase)) return Vendors[i, 1];
            return s;
        }

        // «SKHynix_HFS001TEJ9X162N» -> «HFS001TEJ9X162N»: фирма показана отдельно
        public static string DiskModel(string model, string vendor)
        {
            model = Name(model == null ? null : model.Replace('_', ' '));
            if (model == null || vendor == null) return model;
            string brand = vendor == "SK hynix" ? "SK ?hynix" : vendor == "Western Digital" ? "WDC|Western Digital" : Regex.Escape(vendor);
            return Text(Regex.Replace(model, "^(NVMe )?(" + brand + ")[ -]+", "", RegexOptions.IgnoreCase));
        }

        // «Controller0-ChannelA-DIMM0» -> «контроллер 0, канал A, DIMM 0»; незнакомую запись не трогаем
        public static string Slot(string s)
        {
            s = Text(s);
            var m = Regex.Match(s ?? "", @"^(?:Controller(\d+)-)?Channel([A-Z])-DIMM(\d+)$", RegexOptions.IgnoreCase);
            if (!m.Success) return s;
            return (m.Groups[1].Success ? "контроллер " + m.Groups[1].Value + ", " : "") + "канал " + m.Groups[2].Value + ", DIMM " + m.Groups[3].Value;
        }

        // Ноутбучные обозначения вида U3E1 — это метка на плате, а не тип сокета
        public static string Socket(string s)
        {
            s = Text(s);
            return s != null && Regex.IsMatch(s, @"^(Socket |FC)?(AM\d|LGA ?\d+|BGA ?\d+|F[PTM]\d|s?TR[X45]\w*|SP\d)", RegexOptions.IgnoreCase) ? s : null;
        }

        public static string CpuFamily(string s)
        {
            var m = Regex.Match(s ?? "", @"Family (\d+) Model (\d+) Stepping (\d+)");
            return m.Success ? "семейство " + m.Groups[1].Value + ", модель " + m.Groups[2].Value + ", степпинг " + m.Groups[3].Value : null;
        }

        public static string NvmeId(string s) { return s.Trim().TrimEnd('.').Replace('_', ' '); }
    }

    public static class Collector
    {
        // Недоступное на старых Windows свойство не должно ронять раздел
        static object Raw(ManagementBaseObject o, string p)
        {
            try { return o[p]; } catch (ManagementException) { return null; }
        }
        static string S(ManagementBaseObject o, string p)
        {
            object v = Raw(o, p);
            return v == null ? null : Clean.Text(Convert.ToString(v, CultureInfo.InvariantCulture));
        }
        static ulong U(ManagementBaseObject o, string p)
        {
            object v = Raw(o, p);
            try { return v == null ? 0 : Convert.ToUInt64(v, CultureInfo.InvariantCulture); }
            catch (OverflowException) { return 0; }
        }
        static string Num(ulong v, string unit) { return v == 0 ? null : Clean.Number(v) + " " + unit; }
        static string Cache(ulong kb) { return kb == 0 ? null : kb < 1024 ? kb + " КБ" : Clean.Number(kb / 1024.0) + " МБ"; }
        static string Chars(ManagementBaseObject o, string p)
        {
            var a = Raw(o, p) as ushort[];
            return a == null ? null : Clean.Text(new string(a.Where(c => c != 0).Select(c => (char)c).ToArray()));
        }
        static string Date(string cim)   // без перевода пояса: дата BIOS хранится без времени
        {
            return cim != null && cim.Length >= 8 ? cim.Substring(6, 2) + "." + cim.Substring(4, 2) + "." + cim.Substring(0, 4) : null;
        }
        static string Map(ulong key, string pairs)   // "8=DIMM;12=SO-DIMM"
        {
            return pairs.Split(';').Where(x => x.StartsWith(key + "=")).Select(x => x.Substring(x.IndexOf('=') + 1)).FirstOrDefault();
        }

        static List<ManagementBaseObject> Query(string cls, string ns = @"root\cimv2")
        {
            var opt = new EnumerationOptions { Timeout = TimeSpan.FromSeconds(20) };
            using (var q = new ManagementObjectSearcher(new ManagementScope(ns), new ObjectQuery("SELECT * FROM " + cls), opt))
            using (var r = q.Get()) return r.Cast<ManagementBaseObject>().ToList();
        }
        static List<ManagementBaseObject> TryQuery(string cls, string ns)
        {
            try { return Query(cls, ns); } catch (ManagementException) { return new List<ManagementBaseObject>(); }
        }

        public static List<Section> All()
        {
            var r = new List<Section>();
            Run(r, "Компьютер", Computer);
            Run(r, "Процессор", Cpu);
            Run(r, "Материнская плата и BIOS", Board);
            Run(r, "Оперативная память", Memory);
            Run(r, "Диски", Disks);
            Run(r, "Видеокарты", Gpus);
            Run(r, "Мониторы", Monitors);
            Run(r, "Сетевые адаптеры", Network);
            Run(r, "Звук", Sound);
            Run(r, "Батарея", Battery);
            return r;
        }

        // Сбой одного раздела виден в нём самом и не мешает остальным
        static void Run(List<Section> all, string title, Func<IEnumerable<Item>> f)
        {
            var s = new Section { Title = title };
            try { s.Items.AddRange(f()); }
            catch (Exception e) { s.Items.Add(new Item("Не удалось получить данные").Add("Ошибка", e.Message)); }
            if (s.Items.Count == 0) s.Items.Add(new Item("Не обнаружено").Add("Состояние", "Windows не сообщает об устройствах этого типа"));
            all.Add(s);
        }

        static IEnumerable<Item> Computer()
        {
            var cs = Query("Win32_ComputerSystem").First();
            var pr = Query("Win32_ComputerSystemProduct").First();
            var os = Query("Win32_OperatingSystem").First();
            string vendor = Clean.Vendor(S(cs, "Manufacturer")), model = Clean.Name(S(cs, "Model")), family = Clean.Name(S(pr, "Version"));
            string win = Regex.Replace(Clean.Name(S(os, "Caption")) ?? "Windows", "^(Microsoft|Майкрософт) ", "");
            yield return new Item(((vendor ?? "") + " " + (family ?? model ?? "ПК")).Trim())
                .Add("Производитель", vendor).Add("Название", family).Add("Модель", model)
                .Serial("Серийный номер", S(pr, "IdentifyingNumber"))
                .Add("Имя компьютера", S(cs, "Name"))
                .Add("Система", win + ", сборка " + S(os, "BuildNumber"));
        }

        static IEnumerable<Item> Cpu()
        {
            foreach (var o in Query("Win32_Processor"))
            {
                string name = Clean.Name(S(o, "Name"));
                yield return new Item(name ?? "Процессор")
                    .Add("Производитель", Clean.Vendor(S(o, "Manufacturer")))
                    .Add("Модель", name)
                    .Add("Серийный номер", Clean.Serial(S(o, "SerialNumber")) ?? "процессор не сообщает")
                    .Add("Ядер / потоков", U(o, "NumberOfCores") + " / " + U(o, "NumberOfLogicalProcessors"))
                    .Add("Базовая частота", U(o, "MaxClockSpeed") == 0 ? null : (U(o, "MaxClockSpeed") / 1000.0).ToString("0.0#") + " ГГц")
                    .Add("Кэш L2", Cache(U(o, "L2CacheSize"))).Add("Кэш L3", Cache(U(o, "L3CacheSize")))
                    .Add("Сокет", Clean.Socket(S(o, "SocketDesignation"))).Add("Ревизия", Clean.CpuFamily(S(o, "Description")));
            }
        }

        static IEnumerable<Item> Board()
        {
            foreach (var o in Query("Win32_BaseBoard"))
                yield return new Item("Плата " + (S(o, "Product") ?? ""))
                    .Add("Производитель", Clean.Vendor(S(o, "Manufacturer"))).Add("Модель", S(o, "Product")).Add("Версия", S(o, "Version"))
                    .Serial("Серийный номер", S(o, "SerialNumber"));
            foreach (var o in Query("Win32_BIOS"))
                yield return new Item("BIOS " + (Clean.Name(S(o, "SMBIOSBIOSVersion")) ?? ""))
                    .Add("Производитель", Clean.Vendor(S(o, "Manufacturer"))).Add("Версия", Clean.Name(S(o, "SMBIOSBIOSVersion"))).Add("Дата", Date(S(o, "ReleaseDate")));
        }

        static IEnumerable<Item> Memory()
        {
            var mods = Query("Win32_PhysicalMemory");
            var arr = Query("Win32_PhysicalMemoryArray");
            ulong total = 0, max = 0, slots = 0;
            foreach (var o in mods) total += U(o, "Capacity");
            foreach (var o in arr) { max += U(o, "MaxCapacityEx"); slots += U(o, "MemoryDevices"); }
            yield return new Item("Всего " + Clean.Gib(total))
                .Add("Установлено", Clean.Gib(total)).Add("Занято слотов", slots == 0 ? null : mods.Count + " из " + slots)
                .Add("Максимум (по данным BIOS)", max == 0 ? null : Clean.Gib(max * 1024));
            int n = 0;
            foreach (var o in mods)
            {
                string vendor = Clean.MemoryVendor(S(o, "Manufacturer")), slot = Clean.Slot(S(o, "DeviceLocator"));
                string type = Map(U(o, "SMBIOSMemoryType"), "20=DDR;21=DDR2;24=DDR3;26=DDR4;27=LPDDR;28=LPDDR2;29=LPDDR3;30=LPDDR4;34=DDR5;35=LPDDR5");
                yield return new Item("Модуль " + ++n + ": " + (vendor == null ? "" : vendor + " ") + Clean.Gib(U(o, "Capacity")))
                    .Add("Производитель", vendor ?? "не указан").Add("Партномер", S(o, "PartNumber"))
                    .Serial("Серийный номер", S(o, "SerialNumber"))
                    .Add("Объём", Clean.Gib(U(o, "Capacity"))).Add("Тип", type)
                    .Add("Форм-фактор", Map(U(o, "FormFactor"), "8=DIMM;12=SO-DIMM"))
                    .Add("Скорость модуля", Num(U(o, "Speed"), "МТ/с")).Add("Рабочая скорость", Num(U(o, "ConfiguredClockSpeed"), "МТ/с"))
                    .Add("Напряжение", U(o, "ConfiguredVoltage") == 0 ? null : (U(o, "ConfiguredVoltage") / 1000.0).ToString("0.0##") + " В")
                    .Add("Рангов", (U(o, "Attributes") & 15) == 0 ? null : (U(o, "Attributes") & 15).ToString())
                    .Add("Слот", slot ?? S(o, "BankLabel"));
            }
        }

        static IEnumerable<Item> Disks()
        {
            foreach (var o in Query("MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage").OrderBy(x => U(x, "DeviceId")))
            {
                string raw = S(o, "Model") ?? S(o, "FriendlyName"), vendor = Clean.Vendor(S(o, "Manufacturer")) ?? Clean.DiskVendor(raw);
                string model = Clean.DiskModel(raw, vendor), sn = S(o, "SerialNumber");
                bool id = Clean.IsNvmeId(sn);
                string serial = U(o, "BusType") == 17 ? Clean.AdapterSerial(S(o, "AdapterSerialNumber")) : null;
                ulong size = U(o, "Size"), rpm = U(o, "SpindleSpeed");
                yield return new Item(((vendor ?? "") + " " + (model ?? "Диск")).Trim())
                    .Add("Производитель", vendor ?? "не указан").Add("Модель", model)
                    .Serial("Серийный номер", serial ?? (id ? null : sn))
                    .Add("Идентификатор NVMe", id ? Clean.NvmeId(sn) : null)
                    .Add("Объём", Clean.DiskSize(size))
                    .Add("Тип", Map(U(o, "MediaType"), "3=HDD;4=SSD;5=SCM"))
                    .Add("Интерфейс", Map(U(o, "BusType"), "1=SCSI;3=ATA;7=USB;8=RAID;10=SAS;11=SATA;12=SD;13=MMC;17=NVMe;19=UFS"))
                    .Add("Обороты", rpm == 0 || rpm == uint.MaxValue ? null : Num(rpm, "об/мин"))
                    .Add("Прошивка", S(o, "FirmwareVersion"))
                    .Add("Состояние", Map(U(o, "HealthStatus"), "0=Исправен;1=Предупреждение;2=Неисправен"));
            }
        }

        static IEnumerable<Item> Gpus()
        {
            foreach (var o in Query("Win32_VideoController"))
            {
                string pnp = S(o, "PNPDeviceID"), drv = null, loc = null;
                ulong mem = 0;
                if (pnp != null)
                    using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + pnp))
                        if (k != null) { drv = k.GetValue("Driver") as string; loc = k.GetValue("LocationInformation") as string; }
                if (drv != null)
                    using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + drv))
                        if (k != null) { object v = k.GetValue("HardwareInformation.qwMemorySize"); if (v is long) mem = (ulong)(long)v; }
                // Графика на шине PCI 0 — часть процессора; её «видеопамять» это ОЗУ
                bool integrated = loc != null && Regex.IsMatch(loc, @"\(0,\d+,\d+\)$");
                ulong w = U(o, "CurrentHorizontalResolution");
                yield return new Item(Clean.Name(S(o, "Name")) ?? "Видеокарта")
                    .Add("Производитель чипа", Clean.Vendor(S(o, "AdapterCompatibility"))).Add("Производитель платы", Clean.BoardVendor(pnp))
                    .Add("Модель", Clean.Name(S(o, "Name"))).Add("Серийный номер", "Windows не сообщает")
                    .Add("Вид", integrated ? "встроенная" : null)
                    .Add(integrated ? "Память (общая с ОЗУ)" : "Видеопамять", mem == 0 ? null : Clean.Gib(mem))
                    .Add("Текущий режим", w == 0 ? null : w + " × " + U(o, "CurrentVerticalResolution") + ", " + U(o, "CurrentRefreshRate") + " Гц")
                    .Add("Драйвер", S(o, "DriverVersion")).Add("Дата драйвера", Date(S(o, "DriverDate")));
            }
        }

        static IEnumerable<Item> Monitors()
        {
            var size = TryQuery("WmiMonitorBasicDisplayParams", @"root\wmi");
            var conn = TryQuery("WmiMonitorConnectionParams", @"root\wmi");
            foreach (var o in Query("WmiMonitorID", @"root\wmi"))
            {
                string inst = S(o, "InstanceName"), code = Chars(o, "ManufacturerName"), name = Chars(o, "UserFriendlyName");
                var p = size.FirstOrDefault(x => S(x, "InstanceName") == inst);
                var c = conn.FirstOrDefault(x => S(x, "InstanceName") == inst);
                double w = p == null ? 0 : U(p, "MaxHorizontalImageSize"), h = p == null ? 0 : U(p, "MaxVerticalImageSize");
                ulong year = U(o, "YearOfManufacture"), week = U(o, "WeekOfManufacture");
                string diag = w == 0 || h == 0 ? null : (Math.Sqrt(w * w + h * h) / 2.54).ToString("0.#") + "″";
                ulong tech = c == null ? ulong.MaxValue : U(c, "VideoOutputTechnology");
                bool panel = tech == 11 || tech == 6 || tech == 2147483648;
                yield return new Item(name ?? ((panel ? "Встроенный экран " : "Монитор ") + diag).Trim())
                    .Add("Производитель", Clean.MonitorVendor(code)).Add("Модель", name).Add("Код модели", code + Chars(o, "ProductCodeID"))
                    .Serial("Серийный номер", Chars(o, "SerialNumberID"))
                    .Add("Размер", diag == null ? null : diag + " (" + w + " × " + h + " см)")
                    .Add("Год выпуска", year == 0 ? null : year + (week > 0 && week < 54 ? ", неделя " + week : ""))
                    .Add("Подключение", panel ? "встроенный экран" : Map(tech, "0=VGA;4=DVI;5=HDMI;10=DisplayPort"));
            }
        }

        static IEnumerable<Item> Network()
        {
            // PhysicalAdapter у Windows включает VPN и виртуальные машины, поэтому отбираем по шине
            foreach (var o in Query("Win32_NetworkAdapter").Where(x => Regex.IsMatch(S(x, "PNPDeviceID") ?? "", @"^(PCI|USB)\\", RegexOptions.IgnoreCase)))
            {
                bool up = U(o, "NetConnectionStatus") == 2;
                yield return new Item(Clean.Name(S(o, "Name")) ?? "Адаптер")
                    .Add("Производитель", Clean.Vendor(S(o, "Manufacturer"))).Add("Модель", Clean.Name(S(o, "Name"))).Add("MAC-адрес", S(o, "MACAddress"))
                    .Add("Состояние", up ? "подключён" : "не подключён")
                    .Add("Скорость", up ? Num(U(o, "Speed") / 1000000, "Мбит/с") : null);
            }
        }

        static IEnumerable<Item> Sound()
        {
            foreach (var o in Query("Win32_SoundDevice"))
                yield return new Item(Clean.Name(S(o, "Name")) ?? "Звуковое устройство").Add("Производитель", Clean.Vendor(S(o, "Manufacturer"))).Add("Модель", Clean.Name(S(o, "Name")));
        }

        static IEnumerable<Item> Battery()
        {
            var bats = Query("Win32_Battery");
            if (bats.Count == 0) yield break;
            string charge = string.Join(", ", bats.Select(b => U(b, "EstimatedChargeRemaining") + " %"));
            foreach (var b in BatteryReport())
            {
                Func<string, string> x = n => b.Elements().Where(e => e.Name.LocalName == n).Select(e => Clean.Text(e.Value)).FirstOrDefault();
                ulong design, full;
                ulong.TryParse(x("DesignCapacity"), out design);
                ulong.TryParse(x("FullChargeCapacity"), out full);
                string cycles = x("CycleCount");
                yield return new Item(("Батарея " + x("Manufacturer") + " " + x("Id")).Trim())
                    .Add("Производитель", x("Manufacturer") ?? "не указан").Add("Модель", x("Id")).Serial("Серийный номер", x("SerialNumber"))
                    .Add("Тип", Chemistry(x("Chemistry"))).Add("Заряд", charge)
                    .Add("Ёмкость новой", Clean.WattHours(design)).Add("Ёмкость сейчас", Clean.WattHours(full))
                    .Add("Сохранилось ёмкости", design == 0 || full == 0 ? null : (100.0 * full / design).ToString("0") + " %")
                    .Add("Циклов заряда", cycles == "0" ? null : cycles);
            }
        }

        static string Chemistry(string s)
        {
            string u = (s ?? "").ToUpperInvariant();
            return u == "LIP" ? "литий-полимерная" : u == "LION" || u == "LI-I" ? "литий-ионная" : u == "NIMH" ? "никель-металлгидридная" : s;
        }

        // BatteryStaticData в WMI на части ноутбуков отвечает «Общий сбой», powercfg работает без прав администратора
        static List<XElement> BatteryReport()
        {
            string file = Path.Combine(Path.GetTempPath(), "pc-hardware-info-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), "/batteryreport /xml /output \"" + file + "\"")
                    { UseShellExecute = false, CreateNoWindow = true };
                using (var p = Process.Start(psi))
                    if (!p.WaitForExit(20000)) { p.Kill(); p.WaitForExit(); throw new TimeoutException("powercfg не ответил за 20 секунд"); }
                if (!File.Exists(file)) throw new IOException("powercfg не создал отчёт о батарее");
                return XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "Battery").ToList();
            }
            finally { File.Delete(file); }
        }
    }

    public static class Report
    {
        public static string Text(IEnumerable<Section> sections)
        {
            var b = new StringBuilder("PC Hardware Info, отчёт от " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + "\r\n");
            foreach (var s in sections)
            {
                b.Append("\r\n=== " + s.Title + " ===\r\n");
                foreach (var i in s.Items) b.Append("\r\n" + Text(i));
            }
            return b.ToString();
        }
        public static string Text(Item i)
        {
            return i.Title + "\r\n" + string.Concat(i.Props.Select(p => "  " + p.Key + ": " + p.Value + "\r\n"));
        }
    }

    // Цвета текущей темы приложений Windows
    public class Theme
    {
        public bool Dark;
        public Color Back, Side, Text, Dim, Line, Hover, Accent;

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);

        public static Theme Current()
        {
            if (SystemInformation.HighContrast)
                return new Theme { Back = SystemColors.Window, Side = SystemColors.Window, Text = SystemColors.WindowText, Dim = SystemColors.WindowText,
                    Line = SystemColors.WindowText, Hover = SystemColors.Window, Accent = SystemColors.WindowText };
            return For(Read(@"Themes\Personalize", "AppsUseLightTheme") as int? == 0);
        }
        public static Theme For(bool dark)
        {
            // Палитра акцента: 8 цветов RGBA от светлого к тёмному; берём те же, что и Windows 11
            var p = Read(@"Explorer\Accent", "AccentPalette") as byte[];
            int i = dark ? 4 : 16;
            Color accent = p != null && p.Length >= 32 ? Color.FromArgb(p[i], p[i + 1], p[i + 2]) : dark ? Color.FromArgb(96, 205, 255) : Color.FromArgb(0, 95, 184);
            return dark
                ? new Theme { Dark = true, Back = Rgb(0x272727), Side = Rgb(0x202020), Text = Rgb(0xFFFFFF), Dim = Rgb(0xB4B4B4), Line = Rgb(0x3A3A3A), Hover = Rgb(0x3A3A3A), Accent = accent }
                : new Theme { Back = Rgb(0xFFFFFF), Side = Rgb(0xF3F3F3), Text = Rgb(0x1A1A1A), Dim = Rgb(0x5C5C5C), Line = Rgb(0xDDDDDD), Hover = Rgb(0xE5E5E5), Accent = accent };
        }
        static Color Rgb(int v) { return Color.FromArgb(255, v >> 16, (v >> 8) & 255, v & 255); }
        static object Read(string key, string name)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\" + key)) return k == null ? null : k.GetValue(name);
        }
        public void TitleBar(IntPtr h) { int on = Dark ? 1 : 0; DwmSetWindowAttribute(h, 20, ref on, 4); }   // DWMWA_USE_IMMERSIVE_DARK_MODE
        public void Native(Control c) { SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null); }
    }

    // Плоские панель и меню в цветах темы
    class ThemeRenderer : ToolStripProfessionalRenderer
    {
        readonly Theme t;
        public ThemeRenderer(Theme theme) { t = theme; RoundedEdges = false; }
        static void Fill(Graphics g, Color c, Rectangle r) { using (var b = new SolidBrush(c)) g.FillRectangle(b, r); }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { Fill(e.Graphics, e.ToolStrip.BackColor, e.AffectedBounds); }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown)
                using (var p = new Pen(t.Line)) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
        void Item(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled || !(e.Item.Selected || e.Item.Pressed)) return;
            var r = new Rectangle(Point.Empty, e.Item.Size);
            if (e.Item.Owner is ToolStripDropDown) r.Inflate(-2, 0);
            Fill(e.Graphics, t.Hover, r);
        }
        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) { Item(e); }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) { Item(e); }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            // Отключённый пункт рисуем сами: базовый класс берёт серый из светлой темы
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, e.Item.Enabled && !(e.Item is ToolStripStatusLabel) ? t.Text : t.Dim, e.TextFormat);
        }
    }

    // Без горизонтальной прокрутки: длинные имена Windows показывает подсказкой
    class SideTree : TreeView
    {
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.Style |= 0x8000; return p; } }   // TVS_NOHSCROLL
    }

    public class MainForm : Form
    {
        public const string AppName = "PC Hardware Info";
        readonly TreeView tree = new SideTree { Dock = DockStyle.Fill, HideSelection = false, BorderStyle = BorderStyle.None, FullRowSelect = true, ShowLines = false };
        readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.None, ShowItemToolTips = true };
        readonly ToolStripButton refresh = new ToolStripButton("Обновить"), copy = new ToolStripButton("Копировать"), export = new ToolStripButton("Экспорт…");
        readonly ToolStripStatusLabel status = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        readonly SplitContainer split;
        readonly ToolStrip bar;
        readonly StatusStrip foot;
        readonly ContextMenuStrip menu = new ContextMenuStrip { ShowImageMargin = false };
        readonly Font bold;
        List<Section> data = new List<Section>();
        Theme theme = Theme.Current();
        public bool Loaded { get; private set; }

        public MainForm()
        {
            Text = AppName;
            Font = SystemFonts.MessageBoxFont;
            bold = new Font(Font, FontStyle.Bold);
            using (var ico = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) if (ico != null) Icon = new Icon(ico);
            float k; using (var g = CreateGraphics()) k = g.DpiX / 96f;
            ClientSize = new Size((int)(960 * k), (int)(620 * k));
            MinimumSize = new Size((int)(560 * k), (int)(360 * k));
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            list.Columns.Add("Свойство", (int)(210 * k));
            list.Columns.Add("Значение", (int)(380 * k));
            list.SmallImageList = new ImageList { ImageSize = new Size(1, (int)(24 * k)) };   // задаёт высоту строк
            tree.ItemHeight = (int)(26 * k);
            split = new SplitContainer { Dock = DockStyle.Fill, Size = ClientSize, FixedPanel = FixedPanel.Panel1, SplitterDistance = (int)(300 * k), SplitterWidth = 1 };
            split.Panel1.Padding = new Padding((int)(4 * k), (int)(6 * k), 0, 0);
            split.Panel2.Padding = new Padding((int)(12 * k), (int)(6 * k), 0, 0);
            split.Panel1.Controls.Add(tree);
            split.Panel2.Controls.Add(list);
            bar = new ToolStrip(refresh, copy, export) { GripStyle = ToolStripGripStyle.Hidden, Font = Font, Padding = new Padding((int)(6 * k), (int)(4 * k), 0, (int)(4 * k)) };
            foreach (ToolStripItem b in bar.Items) b.Padding = new Padding((int)(6 * k), (int)(3 * k), (int)(6 * k), (int)(3 * k));
            foot = new StatusStrip { Font = Font, SizingGrip = false };
            foot.Items.Add(status);
            Controls.Add(split); Controls.Add(bar); Controls.Add(foot);

            menu.Font = Font;
            menu.Items.Add("Копировать значение", null, delegate { CopyText(string.Join("\r\n", Selected().Select(i => i.SubItems[1].Text == "" ? i.Text : i.SubItems[1].Text))); });
            menu.Items.Add("Копировать строку", null, delegate { CopyText(SelectedRows()); });
            menu.Opening += (s, e) => e.Cancel = list.SelectedItems.Count == 0;
            list.ContextMenuStrip = menu;

            refresh.ToolTipText = "Опросить железо заново (F5)";
            copy.ToolTipText = "Копировать выделенные строки или весь раздел (Ctrl+C)";
            export.ToolTipText = "Сохранить полный отчёт в файл (Ctrl+S)";
            refresh.Click += delegate { LoadData(); };
            copy.Click += delegate { CopyCurrent(); };
            export.Click += delegate { Export(); };
            tree.AfterSelect += delegate { ShowNode(); };
            list.Resize += delegate { FitColumns(); };
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.F5 && refresh.Enabled) LoadData();
                else if (e.Control && e.KeyCode == Keys.C) CopyCurrent();
                else if (e.Control && e.KeyCode == Keys.S && export.Enabled) Export();
                else return;
                e.Handled = e.SuppressKeyPress = true;
            };
            ApplyTheme(Theme.Current());
            Shown += delegate { LoadData(); };
        }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            BackColor = split.BackColor = theme.Line;
            split.Panel1.BackColor = tree.BackColor = bar.BackColor = foot.BackColor = theme.Side;
            split.Panel2.BackColor = list.BackColor = menu.BackColor = theme.Back;
            tree.ForeColor = list.ForeColor = theme.Text;
            bar.Renderer = foot.Renderer = menu.Renderer = new ThemeRenderer(theme);
            theme.TitleBar(Handle);
            theme.Native(tree);
            theme.Native(list);
            ShowNode();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // WM_SETTINGCHANGE: пользователь переключил тему или цвет Windows
            if (m.Msg == 0x1A && m.LParam != IntPtr.Zero && Marshal.PtrToStringUni(m.LParam) == "ImmersiveColorSet") BeginInvoke((Action)(() => ApplyTheme(Theme.Current())));
        }

        void FitColumns()
        {
            int w = list.Width - SystemInformation.VerticalScrollBarWidth - list.Columns[0].Width - 4;   // место под прокрутку держим всегда
            if (w > 100) list.Columns[1].Width = w;
        }

        async void LoadData()
        {
            refresh.Enabled = copy.Enabled = export.Enabled = false;
            Loaded = false;
            status.Text = "Опрашиваю железо…";
            var fresh = await Task.Run(() => Collector.All());
            if (IsDisposed) return;
            data = fresh;
            tree.BeginUpdate();
            tree.Nodes.Clear();
            var root = tree.Nodes.Add("Сводка");
            foreach (var s in data)
            {
                var n = tree.Nodes.Add(s.Title);
                n.Tag = s;
                foreach (var i in s.Items) n.Nodes.Add(i.Title).Tag = i;
            }
            tree.ExpandAll();
            tree.EndUpdate();
            tree.SelectedNode = root;
            root.EnsureVisible();
            refresh.Enabled = copy.Enabled = export.Enabled = true;
            status.Text = "Обновлено в " + DateTime.Now.ToString("HH:mm:ss");
            Loaded = true;
        }

        void ShowNode()
        {
            var tag = tree.SelectedNode == null ? null : tree.SelectedNode.Tag;
            list.BeginUpdate();
            list.Items.Clear();
            if (tag == null)
                foreach (var s in data) for (int i = 0; i < s.Items.Count; i++) Row(i == 0 ? s.Title : "", s.Items[i].Title);
            else
                foreach (var i in tag is Section ? ((Section)tag).Items : new List<Item> { (Item)tag })
                {
                    // Заголовок устройства — обычная строка: заголовки групп ListView нечитаемы в тёмной теме
                    list.Items.Add(new ListViewItem(new[] { i.Title, "" }) { Font = bold, ForeColor = theme.Accent, ToolTipText = i.Title });
                    foreach (var p in i.Props) Row(p.Key, p.Value);
                }
            list.EndUpdate();
            FitColumns();
        }
        void Row(string a, string b)
        {
            var i = new ListViewItem(a) { UseItemStyleForSubItems = false, ForeColor = theme.Dim, ToolTipText = b };
            i.SubItems.Add(b).ForeColor = theme.Text;
            list.Items.Add(i);
        }

        IEnumerable<ListViewItem> Selected() { return list.SelectedItems.Cast<ListViewItem>(); }
        string SelectedRows()
        {
            return string.Join("\r\n", Selected().Select(i => i.Text == "" ? i.SubItems[1].Text : i.SubItems[1].Text == "" ? i.Text : i.Text + ": " + i.SubItems[1].Text));
        }

        public string CurrentText()
        {
            if (list.SelectedItems.Count > 0) return SelectedRows();
            var tag = tree.SelectedNode == null ? null : tree.SelectedNode.Tag;
            if (tag is Item) return Report.Text((Item)tag);
            if (tag is Section) return string.Join("\r\n", ((Section)tag).Items.Select(i => Report.Text(i)));
            return Report.Text(data);
        }

        void CopyCurrent() { if (copy.Enabled) CopyText(CurrentText()); }

        void CopyText(string t)
        {
            if (string.IsNullOrEmpty(t)) return;
            try { Clipboard.SetText(t); status.Text = "Скопировано"; }
            catch (ExternalException) { status.Text = "Буфер обмена занят другой программой, повторите"; }
        }

        void Export()
        {
            using (var d = new SaveFileDialog { Title = "Экспорт отчёта", Filter = "Текстовый файл (*.txt)|*.txt", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), FileName = AppName + " " + DateTime.Now.ToString("yyyy-MM-dd") + ".txt" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { SaveReport(d.FileName); status.Text = "Сохранено: " + d.FileName; }
                catch (Exception e) { MessageBox.Show(this, e.Message, "Не удалось сохранить отчёт", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }
        }
        public void SaveReport(string path) { File.WriteAllText(path, Report.Text(data), new UTF8Encoding(true)); }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
