namespace showData.Services;

public static class AppPaths
{
    public static string ConfigDirectory
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("WEIGHSENSE_CONFIG_DIR");
            if (!string.IsNullOrWhiteSpace(custom)) return custom;

            // 插件目录：WeighSense/appsettings.json 直接放在程序目录下。
            var localConfig = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            if (File.Exists(localConfig)) return AppContext.BaseDirectory;

            // 旧布局兼容：WeighSense/Modules/WeighSense
            var moduleConfig = Path.Combine(AppContext.BaseDirectory, "Modules", "WeighSense");
            if (Directory.Exists(moduleConfig)) return moduleConfig;

            if (OperatingSystem.IsLinux() && Directory.Exists("/etc/weighsense")) return "/etc/weighsense";
            return Path.Combine(AppContext.BaseDirectory, "config");
        }
    }

    public static string DataDirectory
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("WEIGHSENSE_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(custom)) return custom;

            var localData = Path.Combine(AppContext.BaseDirectory, "data");
            if (Directory.Exists(localData)) return localData;

            if (OperatingSystem.IsLinux() && Directory.Exists("/var/lib/weighsense")) return "/var/lib/weighsense";
            return localData;
        }
    }

    public static string StandardsFile => Path.Combine(ConfigDirectory, "standards.json");
    public static string AppConfigFile => Path.Combine(ConfigDirectory, "appsettings.json");

    /// <summary>
    /// 导出目录：程序目录下的 export/。用固定目录而不是文件选择对话框，
    /// 因为 kiosk 环境（无 xdg-desktop-portal）下系统文件选择器常常不可用。
    /// </summary>
    public static string ExportDirectory => Path.Combine(AppContext.BaseDirectory, "export");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(DataDirectory);
    }
}
