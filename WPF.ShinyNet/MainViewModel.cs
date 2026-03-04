using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using WPF.ShinyNet.Services;

namespace WPF.ShinyNet
{
    public partial class MainViewModel : ObservableObject
    {
        private readonly ILogger<MainViewModel> _logger;
        private INetworkService _networkService;

        public MainViewModel(ILogger<MainViewModel> logger)
        {
            _logger = logger;
            ProtocolTypes = new ObservableCollection<string> { "TCP Server", "TCP Client", "UDP" };
            SelectedProtocol = ProtocolTypes[0];

            IsConnected = false;
            ConnectionButtonText = "打开";
            ConnectionStatus = "Ready";

            // 获取字体列表
            AvailableFonts = new ObservableCollection<FontFamily>(Fonts.SystemFontFamilies.OrderBy(f => f.Source));
            var defaultFont = AvailableFonts.FirstOrDefault(f => f.Source.Contains("HarmonyOS Sans SC")) ??
                              AvailableFonts.FirstOrDefault(f => f.Source.Contains("Microsoft YaHei")) ??
                              new FontFamily("Microsoft YaHei");
            SelectedFont = defaultFont;
        }

        // --- 界面设置 ---
        [ObservableProperty]
        private bool _isDarkMode;

        [ObservableProperty]
        private FontFamily _selectedFont;

        public ObservableCollection<FontFamily> AvailableFonts { get; }

        partial void OnIsDarkModeChanged(bool value)
        {
            Application.Current.Resources.MergedDictionaries.Clear();

            var skinResource = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/HandyControl;component/Themes/Skin{(value ? "Dark" : "Default")}.xaml")
            };

            var themeResource = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/HandyControl;component/Themes/Theme.xaml")
            };

            Application.Current.Resources.MergedDictionaries.Add(skinResource);
            Application.Current.Resources.MergedDictionaries.Add(themeResource);
        }

        // --- 接收/发送 设置 ---
        [ObservableProperty]
        private string _receiveFormat = "HEX";

        [ObservableProperty]
        private bool _isReceiveAutoNewline = true;

        [ObservableProperty]
        private string _sendFormat = "HEX";

        // --- 左侧网络设置 ---
        public ObservableCollection<string> ProtocolTypes { get; }

        [ObservableProperty]
        private string _selectedProtocol;

        [ObservableProperty]
        private string _localIp = "127.0.0.1";

        [ObservableProperty]
        private string _localPort = "502";

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private string _connectionButtonText;

        // --- 中间状态与数据 ---
        [ObservableProperty]
        private string _receiveLog = string.Empty;

        [ObservableProperty]
        private string _sendData = string.Empty;

        [ObservableProperty]
        private int _rxCount = 0;

        [ObservableProperty]
        private int _txCount = 0;

        [ObservableProperty]
        private string _connectionStatus;

        // --- 右侧 Modbus 工具 ---
        [ObservableProperty]
        private string _modbusProtocol = "Modbus-RTU";

        [ObservableProperty]
        private string _slaveId = "0x01";

        [ObservableProperty]
        private int _functionCodeIndex = 0; // 0: 03H, 1: 04H etc.

        [ObservableProperty]
        private string _registerAddress = "0x0000";

        [ObservableProperty]
        private string _registerQuantity = "1";

        [ObservableProperty]
        private string _generatedMessage = string.Empty;

        // --- 命令 ---
        [RelayCommand]
        private async Task ToggleConnection()
        {
            if (IsConnected)
            {
                _networkService?.Stop();
            }
            else
            {
                if (SelectedProtocol == "TCP Server")
                    _networkService = new TcpServerService();
                else if (SelectedProtocol == "TCP Client")
                    _networkService = new TcpClientService();
                else if (SelectedProtocol == "UDP")
                    _networkService = new UdpService();

                if (_networkService != null)
                {
                    _networkService.DataReceived += OnDataReceived;
                    _networkService.ErrorRaised += OnErrorRaised;
                    _networkService.ConnectionStateChanged += OnConnectionStateChanged;

                    await _networkService.StartAsync(LocalIp, int.Parse(LocalPort));
                }
            }
        }

        private void OnConnectionStateChanged(bool isConnected)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                IsConnected = isConnected;
                ConnectionButtonText = isConnected ? "关闭" : "打开";
                ConnectionStatus = isConnected ? $"Connected to {LocalIp}:{LocalPort} ({SelectedProtocol})" : "Closed";
                _logger.LogInformation($"Connection state changed: {isConnected} ({SelectedProtocol})");
            });
        }

        private void OnDataReceived(byte[] data)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
            RxCount += data.Length;

            string text = "";
            if (ReceiveFormat == "HEX")
            {
                text = BitConverter.ToString(data).Replace("-", " ") + " ";
            }
            else
            {
                text = Encoding.UTF8.GetString(data);
            }

            if (IsReceiveAutoNewline)
            {
                text += "\r\n";
            }

            // 简单控制长度，防止内存溢出
            if (ReceiveLog.Length > 50000)
            {
                ReceiveLog = ReceiveLog.Substring(ReceiveLog.Length - 20000);
            }

            ReceiveLog += $"[Recv {ReceiveFormat} {DateTime.Now.ToString("HH:mm:ss")}] {text}\r\n";
            });
        }

        private void OnErrorRaised(string error)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                ReceiveLog += $"\r\n[ERROR] {error}\r\n";
                _logger.LogError(error);
            });
        }

        [RelayCommand]
        private async Task SendDataAsync()
        {
            if (!IsConnected || _networkService == null || string.IsNullOrEmpty(SendData)) return;

            try
            {
                byte[] data;
                if (SendFormat == "HEX")
                {
                    string cleanHex = SendData.Replace(" ", "").Replace("\r", "").Replace("\n", "");
                    if (cleanHex.Length % 2 != 0) cleanHex = "0" + cleanHex;
                    data = new byte[cleanHex.Length / 2];
                    for (int i = 0; i < data.Length; i++)
                    {
                        data[i] = Convert.ToByte(cleanHex.Substring(i * 2, 2), 16);
                    }
                }
                else
                {
                    data = Encoding.UTF8.GetBytes(SendData);
                }

                await _networkService.SendAsync(data);

                TxCount += data.Length;
                ReceiveLog += $"\r\n[Send {SendFormat} {DateTime.Now.ToString("HH:mm:ss")}] {SendData}\r\n";
            }
            catch (Exception ex)
            {
                OnErrorRaised(ex.Message);
            }
        }

        [RelayCommand]
        private void ClearReceive()
        {
            ReceiveLog = string.Empty;
            RxCount = 0;
            TxCount = 0;
        }

        [RelayCommand]
        private void GenerateModbus()
        {
            try
            {
                byte id = Convert.ToByte(SlaveId.Replace("0x", ""), 16);
                byte func = FunctionCodeIndex == 0 ? (byte)0x03 : (byte)0x04; // 简易判断
                ushort addr = Convert.ToUInt16(RegisterAddress.Replace("0x", ""), 16);
                ushort qty = ushort.Parse(RegisterQuantity);

                GeneratedMessage = ModbusUtils.GenerateMessage(ModbusProtocol, id, func, addr, qty);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to generate Modbus message");
                GeneratedMessage = "解析参数错误，请检查输入格式";
            }
        }

        [RelayCommand]
        private void ApplyGeneratedMessage()
        {
            SendData = GeneratedMessage;
        }
    }
}
