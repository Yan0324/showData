using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using showData.Models;
using showData.Services;

namespace showData.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly AppConfigService _config;
    private readonly StandardConfigService _standardService;

    public string[] Modes { get; } = { "Simulator", "ModbusTcp" };
    public string[] TriggerModes { get; } = { "Weight", "Gpio" };
    public ObservableCollection<TestStandard> Products { get; } = new();

    [ObservableProperty] private string _selectedMode = "Simulator";
    [ObservableProperty] private string _sensorName = "";
    [ObservableProperty] private string _ipAddress = "";
    [ObservableProperty] private string _portText = "502";
    [ObservableProperty] private string _triggerMode = "Weight";
    [ObservableProperty] private string _triggerEndpoint = "tcp://*:5570";
    [ObservableProperty] private string _triggerPinName = "";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _standardsPath = "";
    [ObservableProperty] private TestStandard? _selectedProduct;
    [ObservableProperty] private string _productName = "";
    [ObservableProperty] private string _productNominalText = "";
    [ObservableProperty] private string _productToleranceText = "";

    public SettingsViewModel(AppConfigService config, StandardConfigService standards)
    {
        _config = config;
        _standardService = standards;
        var plc = config.Config.Plc;
        SelectedMode = plc.Mode;
        SensorName = plc.SensorName;
        IpAddress = plc.IpAddress;
        PortText = plc.Port.ToString();
        TriggerMode = config.Config.Trigger.Mode;
        TriggerEndpoint = config.Config.Trigger.BindEndpoint;
        TriggerPinName = config.Config.Trigger.PinName;
        StandardsPath = AppPaths.StandardsFile;
        StatusText = $"数据库：{config.DatabasePath}";
        ReloadProducts();
    }

    private void ReloadProducts()
    {
        var selectedId = SelectedProduct?.Id;
        Products.Clear();
        foreach (var p in _standardService.AllStandards) Products.Add(p);
        SelectedProduct = Products.FirstOrDefault(p => p.Id == selectedId) ?? Products.FirstOrDefault();
    }

    partial void OnSelectedProductChanged(TestStandard? value)
    {
        if (value is null) return;
        ProductName = value.Name;
        ProductNominalText = value.NominalG.ToString("0.###", CultureInfo.CurrentCulture);
        ProductToleranceText = value.ToleranceG.ToString("0.###", CultureInfo.CurrentCulture);
    }

    [RelayCommand]
    private void Save()
    {
        var cfg = _config.Config;
        cfg.Plc.Mode = SelectedMode;
        cfg.Plc.SensorName = SensorName;
        cfg.Plc.IpAddress = IpAddress;
        if (int.TryParse(PortText, out var port)) cfg.Plc.Port = port;
        cfg.Trigger.Mode = TriggerMode;
        cfg.Trigger.BindEndpoint = TriggerEndpoint.Trim();
        cfg.Trigger.PinName = TriggerPinName.Trim();
        try
        {
            _config.Save(cfg);
            StatusText = "采集设置已保存（切换模式需重启程序）";
        }
        catch (Exception ex)
        {
            StatusText = $"保存失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private async Task AddProductAsync()
    {
        if (!TryReadProduct(out var name, out var nominal, out var tolerance)) return;
        var id = NextId();
        var product = new TestStandard
        {
            Id = id,
            Name = name,
            NominalG = nominal,
            ToleranceG = tolerance,
            RepeatCount = 1,
            Enabled = true
        };
        Products.Add(product);
        SelectedProduct = product;
        await SaveProductsAsync();
    }

    [RelayCommand]
    private async Task UpdateProductAsync()
    {
        if (SelectedProduct is null) return;
        if (!TryReadProduct(out var name, out var nominal, out var tolerance)) return;
        SelectedProduct.Name = name;
        SelectedProduct.NominalG = nominal;
        SelectedProduct.ToleranceG = tolerance;
        SelectedProduct.Enabled = true;
        await SaveProductsAsync();
    }

    [RelayCommand]
    private async Task DeleteProductAsync()
    {
        if (SelectedProduct is null) return;
        if (Products.Count <= 1)
        {
            StatusText = "至少保留一个产品";
            return;
        }

        Products.Remove(SelectedProduct);
        SelectedProduct = Products.FirstOrDefault();
        await SaveProductsAsync();
    }

    [RelayCommand]
    private async Task SaveProductsAsync()
    {
        try
        {
            await _standardService.SaveAsync(Products.ToList());
            ReloadProducts();
            StatusText = "产品配置已保存";
        }
        catch (Exception ex)
        {
            StatusText = $"产品配置保存失败：{ex.Message}";
        }
    }

    private bool TryReadProduct(out string name, out double nominal, out double tolerance)
    {
        name = ProductName.Trim();
        nominal = 0;
        tolerance = 0;
        if (string.IsNullOrWhiteSpace(name))
        {
            StatusText = "产品名称不能为空";
            return false;
        }

        if (!double.TryParse(ProductNominalText, NumberStyles.Float, CultureInfo.CurrentCulture, out nominal)
            || nominal <= 0)
        {
            StatusText = "参考重量必须是大于 0 的数字（g）";
            return false;
        }

        if (!double.TryParse(ProductToleranceText, NumberStyles.Float, CultureInfo.CurrentCulture, out tolerance)
            || tolerance < 0)
        {
            StatusText = "公差必须是不小于 0 的数字（g）";
            return false;
        }

        return true;
    }

    private static string NextId() => "P" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    [RelayCommand]
    private void ReloadStandards()
    {
        _standardService.Reload();
        ReloadProducts();
        StatusText = "标准重量配置已重新加载";
    }

    [RelayCommand]
    private void OpenStandards()
    {
        try
        {
            Process.Start(new ProcessStartInfo(StandardsPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText = $"无法打开文件：{ex.Message}";
        }
    }
}
