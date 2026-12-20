using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

internal sealed class WmiRequest
{
    internal readonly string Host;
    string username;
    string password;

    internal WmiRequest(string host) { Host = host; }

    internal string SetCredentials(string user, string secret)
    {
        if (String.Equals(Host, Environment.MachineName, StringComparison.OrdinalIgnoreCase)
            || String.Equals(Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(Host, @"^127\.\d+\.\d+\.\d+$"))
            return "Для этого компьютера выберите текущую учётную запись Windows.";
        if (String.IsNullOrEmpty(user) || user.Trim().Length == 0)
            return @"Введите логин, например SERVER01\Ivan или DOMAIN\Ivan.";
        if (String.IsNullOrEmpty(secret)) return "Для удалённого запроса выберите учётную запись с паролем. По умолчанию Windows запрещает сетевой вход с пустым паролем для локальных пользователей.";
        username = user.Trim();
        password = secret;
        return null;
    }

    internal void Apply(ConnectionOptions options)
    {
        if (username == null) return;
        try
        {
            options.Username = username;
            options.Password = password;
        }
        finally { password = null; }
    }
}

internal class Inventory
{
    internal readonly List<string[]> Rows = new List<string[]>();
    internal readonly List<string> Errors = new List<string>();

    readonly Dictionary<string, string> failures = new Dictionary<string, string>();
    readonly List<string> recovered = new List<string>();

    internal void RecordFailure(string category, string message)
    {
        failures[category] = message;
    }

    internal void FinishQueries()
    {
        foreach (KeyValuePair<string, string> failure in failures)
            if (!recovered.Contains(failure.Key))
                Errors.Add(failure.Key + " — " + failure.Value);
    }

    internal static bool ValidHost(string host)
    {
        if (String.IsNullOrEmpty(host) || host.Length > 253) return false;
        string[] labels = host.Split('.');
        bool numeric = Regex.IsMatch(host, @"\A[0-9.]+\z");
        if (numeric && labels.Length != 4) return false;
        foreach (string part in labels)
        {
            if (!Regex.IsMatch(part, @"\A[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\z"))
                return false;
            byte value;
            if (numeric && (!Byte.TryParse(part, out value) ||
                (part.Length > 1 && part[0] == '0'))) return false;
        }
        return true;
    }

    internal static string Explain(Exception ex)
    {
        int code = Marshal.GetHRForException(ex);
        if (ex is UnauthorizedAccessException || code == unchecked((int)0x80041003)
            || code == unchecked((int)0x80070005))
            return "Нет доступа. Проверьте логин, пароль и права выбранной учётной записи на чтение WMI.";
        if (code == unchecked((int)0x8007052F))
            return "Windows ограничила вход для этой учётной записи. Проверьте ограничения входа и наличие пароля.";
        if (code == unchecked((int)0x8007052E))
            return "Не удалось войти. Проверьте имя пользователя и пароль.";
        if (code == unchecked((int)0x80041064))
            return "Для локального запроса выберите текущую учётную запись Windows.";
        if (code == unchecked((int)0x800706BA))
            return "Сервер RPC недоступен. Проверьте адрес, сеть, службу WMI и настройки брандмауэра.";
        return ex.Message + " (0x" + code.ToString("X8") + ")";
    }

    internal void Read(WmiRequest request)
    {
        ConnectionOptions options = new ConnectionOptions();
        request.Apply(options);
        options.Impersonation = ImpersonationLevel.Impersonate;
        options.Authentication = AuthenticationLevel.PacketPrivacy;
        options.Timeout = TimeSpan.FromSeconds(15);
        ManagementScope scope = new ManagementScope(@"\\" + request.Host + @"\root\cimv2", options);
        scope.Connect();

        Query(scope, "Компьютер", "Win32_ComputerSystem", "Model", "Name", "TotalPhysicalMemory");
        Query(scope, "Материнская плата", "Win32_BaseBoard", "Product", "Version");
        Query(scope, "Процессор", "Win32_Processor", "Name", "MaxClockSpeed", "AddressWidth");
        Query(scope, "Оперативная память", "Win32_PhysicalMemory", "PartNumber", "Capacity", "DeviceLocator");
        Query(scope, "Диск", "Win32_DiskDrive", "Model", "Size", "InterfaceType");
        Query(scope, "Видеокарта", "Win32_VideoController", "Name", "AdapterRAM", "VideoProcessor");
        Query(scope, "Сетевой адаптер", "Win32_NetworkAdapter", "Name", "MACAddress", "Speed");
        Query(scope, "Звуковая карта", "Win32_SoundDevice", "Name", "Status");
        Query(scope, "Оптический привод", "Win32_CDROMDrive", "Name", "Drive");
        Query(scope, "Монитор", "Win32_DesktopMonitor", "Name", "ScreenWidth", "ScreenHeight");
        // Сначала сохраняем подробные характеристики, затем дополняем список.
        Query(scope, "Устройства Plug and Play", "Win32_PnPEntity", "Name", "Service", "Status", "ConfigManagerErrorCode");
        FinishQueries();
    }

    // Набор доступных свойств зависит от версии Windows и драйвера.
    static string Get(ManagementBaseObject device, string key)
    {
        foreach (PropertyData p in device.Properties)
            if (String.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase))
                return Convert.ToString(p.Value).Trim();
        return "";
    }

    internal static string Detail(string key, string value)
    {
        if (String.IsNullOrEmpty(value)) return "";
        double n;
        switch (key)
        {
            case "TotalPhysicalMemory":
            case "Size":
            case "Capacity":
            case "AdapterRAM":
                if (!Double.TryParse(value, out n) || n <= 0) return "";
                return (key == "TotalPhysicalMemory" ? "ОЗУ " : "") +
                    (n >= 1073741824 ? (n / 1073741824).ToString("0.##") + " ГиБ"
                                    : (n / 1048576).ToString("0.##") + " МиБ");
            case "Speed":
                if (!Double.TryParse(value, out n) || n <= 0 || n >= 1.84E19) return "";
                return (n / 1000000).ToString("0.##") + " Мбит/с";
            case "MaxClockSpeed": return "до " + value + " МГц";
            case "AddressWidth": return value + " бит";
            case "Version": return "Версия " + value;
            case "MACAddress": return "MAC " + value;
            case "ScreenWidth": return "Ширина " + value + " пикс.";
            case "ScreenHeight": return "Высота " + value + " пикс.";
            case "Service": return "Служба " + value;
            case "ConfigManagerErrorCode": return value == "0" ? "" : "Код ошибки " + value;
            case "Status": return "Состояние " + value;
            default: return value;
        }
    }

    static string Display(string s) { return s.Length == 0 ? "—" : s; }

    // Разные экземпляры одной модели могут иметь одинаковые названия.
    readonly Dictionary<string, string[]> byId =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

    internal string[] AddRow(string id, string title, string maker, string model, string details)
    {
        string[] row;
        if (id.Length > 0 && byId.TryGetValue(id, out row))
        {
            if (row[1] == "—") row[1] = Display(maker);
            if (row[2] == "—") row[2] = Display(model);
            if (row[3] == "—") row[3] = Display(details);
            return row;
        }
        row = new string[] { title, Display(maker), Display(model), Display(details) };
        Rows.Add(row);
        if (id.Length > 0) byId.Add(id, row);
        return row;
    }

    internal void AddPnpRow(string id, string category, string maker, string name, string details)
    {
        string[] row = AddRow(id, category, maker, name, details);
        // Если совпал идентификатор, у исходной строки более точная категория.
        string title = row[0];
        if (!failures.ContainsKey(title)) return;
        if (!recovered.Contains(title)) recovered.Add(title);
        const string prefix = "Неполные данные";
        if (!row[3].StartsWith(prefix, StringComparison.Ordinal))
            row[3] = row[3] == "—" ? prefix : prefix + ". " + row[3];
    }

    internal static string PnpTitle(string guid, string id)
    {
        // В старых версиях Windows свойство PNPClass может отсутствовать.
        switch (guid.Trim('{', '}').ToLowerInvariant())
        {
            case "4d36e965-e325-11ce-bfc1-08002be10318": return "Оптический привод";
            case "4d36e967-e325-11ce-bfc1-08002be10318": return "Диск";
            case "4d36e968-e325-11ce-bfc1-08002be10318": return "Видеокарта";
            case "4d36e96e-e325-11ce-bfc1-08002be10318": return "Монитор";
            case "50127dc3-0f36-415e-a6cc-4cb3be910b65": return "Процессор";
            case "4d36e96b-e325-11ce-bfc1-08002be10318": return "Клавиатура";
            case "4d36e96f-e325-11ce-bfc1-08002be10318": return "Мышь";
            case "4d36e979-e325-11ce-bfc1-08002be10318": return "Принтер";
            case "4d36e972-e325-11ce-bfc1-08002be10318": return "Сетевой адаптер";
            case "4d36e97d-e325-11ce-bfc1-08002be10318": return "Системное устройство";
            case "4d36e978-e325-11ce-bfc1-08002be10318": return "Порт COM/LPT";
            case "4d36e96a-e325-11ce-bfc1-08002be10318": return "Контроллер дисков";
            case "36fc9e60-c465-11cf-8056-444553540000": return "Контроллер или концентратор USB";
            case "6bdd1fc6-810f-11d0-bec7-08002be2092f": return "Камера или сканер";
            case "745a17a0-74d3-11d0-b6fe-00a0c90f57da": return "Устройство HID";
        }
        if (id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase)) return "USB-устройство";
        return "Устройство Plug and Play";
    }

    void Query(ManagementScope scope, string title, string type, string model, params string[] fields)
    {
        try
        {
            EnumerationOptions settings = new EnumerationOptions();
            settings.Timeout = TimeSpan.FromSeconds(15);
            settings.Rewindable = false;
            using (ManagementObjectSearcher search = new ManagementObjectSearcher(
                scope, new ObjectQuery("SELECT * FROM " + type), settings))
            using (ManagementObjectCollection devices = search.Get())
            {
                foreach (ManagementObject device in devices)
                using (device)
                {
                    bool network = type == "Win32_NetworkAdapter";
                    if (network && Get(device, "MACAddress") == "") continue;
                    string maker = Get(device, "Manufacturer");
                    if (type == "Win32_VideoController") maker = Get(device, "AdapterCompatibility");
                    if (type == "Win32_DesktopMonitor") maker = Get(device, "MonitorManufacturer");
                    List<string> details = new List<string>();
                    foreach (string key in fields)
                    {
                        string part = Detail(key, Get(device, key));
                        if (part != "") details.Add(part);
                    }
                    string id = Get(device, "PNPDeviceID");
                    string name = Get(device, model);
                    string category = title;
                    if (type == "Win32_PnPEntity")
                    {
                        if (id == "") id = Get(device, "DeviceID");
                        if (name == "") name = Get(device, "Description");
                        if (name == "") name = Get(device, "Caption");
                        category = PnpTitle(Get(device, "ClassGuid"), id);
                        if (id != "") details.Add("ID " + id);
                        AddPnpRow(id, category, maker, name, String.Join(", ", details.ToArray()));
                        continue;
                    }
                    AddRow(id, category, maker, name, String.Join(", ", details.ToArray()));
                }
            }
        }
        catch (ManagementException ex) { RecordFailure(title, Explain(ex)); }
        catch (COMException ex) { RecordFailure(title, Explain(ex)); }
        catch (UnauthorizedAccessException ex) { RecordFailure(title, Explain(ex)); }
    }
}
