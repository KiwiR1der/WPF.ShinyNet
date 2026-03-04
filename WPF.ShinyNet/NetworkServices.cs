using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WPF.ShinyNet.Services
{
    public interface INetworkService : IDisposable
    {
        event Action<byte[]> DataReceived;
        event Action<string> ErrorRaised;
        event Action<bool> ConnectionStateChanged;

        bool IsConnected { get; }
        
        Task StartAsync(string ip, int port);
        void Stop();
        Task SendAsync(byte[] data);
    }

    public class TcpClientService : INetworkService
    {
        private TcpClient _client;
        private NetworkStream _stream;
        private CancellationTokenSource _cts;

        public event Action<byte[]> DataReceived;
        public event Action<string> ErrorRaised;
        public event Action<bool> ConnectionStateChanged;

        public bool IsConnected => _client?.Client != null && _client.Connected;

        public async Task StartAsync(string ip, int port)
        {
            try
            {
                _client = new TcpClient();
                await _client.ConnectAsync(IPAddress.Parse(ip), port);
                _stream = _client.GetStream();
                _cts = new CancellationTokenSource();

                ConnectionStateChanged?.Invoke(true);
                _ = ReceiveLoopAsync(_cts.Token);
            }
            catch (Exception ex)
            {
                ErrorRaised?.Invoke($"[TCP Client Error] {ex.Message}");
                Stop();
            }
        }

        private async Task ReceiveLoopAsync(CancellationToken token)
        {
            byte[] buffer = new byte[4096];
            try
            {
                while (!token.IsCancellationRequested && IsConnected)
                {
                    int bytesRead = await _stream.ReadAsync(buffer, 0, buffer.Length, token);
                    if (bytesRead > 0)
                    {
                        byte[] data = new byte[bytesRead];
                        Array.Copy(buffer, data, bytesRead);
                        DataReceived?.Invoke(data);
                    }
                    else
                    {
                        break; // Server disconnected
                    }
                }
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                ErrorRaised?.Invoke($"[TCP Client Receive Error] {ex.Message}");
            }
            finally
            {
                Stop();
            }
        }

        public async Task SendAsync(byte[] data)
        {
            if (IsConnected && _stream != null)
            {
                await _stream.WriteAsync(data, 0, data.Length);
            }
        }

        public void Stop()
        {
            try
            {
                _cts?.Cancel();
                _stream?.Close();
                _client?.Close();
            }
            finally
            {
                ConnectionStateChanged?.Invoke(false);
            }
        }

        public void Dispose() => Stop();
    }

    public class TcpServerService : INetworkService
    {
        private TcpListener _listener;
        private CancellationTokenSource _cts;
        private readonly ConcurrentDictionary<string, TcpClient> _clients = new ConcurrentDictionary<string, TcpClient>();

        public event Action<byte[]> DataReceived;
        public event Action<string> ErrorRaised;
        public event Action<bool> ConnectionStateChanged;

        public bool IsConnected { get; private set; }

        public async Task StartAsync(string ip, int port)
        {
            try
            {
                _listener = new TcpListener(IPAddress.Parse(ip), port);
                _listener.Start();
                _cts = new CancellationTokenSource();
                IsConnected = true;

                ConnectionStateChanged?.Invoke(true);
                _ = AcceptLoopAsync(_cts.Token);
            }
            catch (Exception ex)
            {
                ErrorRaised?.Invoke($"[TCP Server Error] {ex.Message}");
                Stop();
            }
        }

        private async Task AcceptLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var client = await _listener.AcceptTcpClientAsync(token);
                    string clientId = client.Client.RemoteEndPoint?.ToString() ?? Guid.NewGuid().ToString();
                    _clients.TryAdd(clientId, client);
                    
                    DataReceived?.Invoke(Encoding.UTF8.GetBytes($"\r\n[Client Connected: {clientId}]\r\n"));
                    
                    _ = ReceiveFromClientAsync(client, clientId, token);
                }
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                ErrorRaised?.Invoke($"[TCP Server Accept Error] {ex.Message}");
            }
        }

        private async Task ReceiveFromClientAsync(TcpClient client, string clientId, CancellationToken token)
        {
            byte[] buffer = new byte[4096];
            try
            {
                using var stream = client.GetStream();
                while (!token.IsCancellationRequested && client.Connected)
                {
                    int bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length, token);
                    if (bytesRead > 0)
                    {
                        byte[] data = new byte[bytesRead];
                        Array.Copy(buffer, data, bytesRead);
                        DataReceived?.Invoke(data);
                    }
                    else
                    {
                        break;
                    }
                }
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            catch (Exception) { }
            finally
            {
                _clients.TryRemove(clientId, out _);
                client.Close();
                DataReceived?.Invoke(Encoding.UTF8.GetBytes($"\r\n[Client Disconnected: {clientId}]\r\n"));
            }
        }

        public async Task SendAsync(byte[] data)
        {
            if (!IsConnected) return;
            foreach (var client in _clients.Values)
            {
                if (client.Connected)
                {
                    try
                    {
                        await client.GetStream().WriteAsync(data, 0, data.Length);
                    }
                    catch { } // Ignore send errors to individual clients
                }
            }
        }

        public void Stop()
        {
            try
            {
                _cts?.Cancel();
                _listener?.Stop();
                foreach (var client in _clients.Values)
                {
                    client.Close();
                }
                _clients.Clear();
            }
            finally
            {
                IsConnected = false;
                ConnectionStateChanged?.Invoke(false);
            }
        }

        public void Dispose() => Stop();
    }

    public class UdpService : INetworkService
    {
        private UdpClient _udpClient;
        private CancellationTokenSource _cts;
        private IPEndPoint _remoteEndPoint;

        public event Action<byte[]> DataReceived;
        public event Action<string> ErrorRaised;
        public event Action<bool> ConnectionStateChanged;

        public bool IsConnected { get; private set; }

        public Task StartAsync(string ip, int port)
        {
            try
            {
                _udpClient = new UdpClient(new IPEndPoint(IPAddress.Parse(ip), port));
                _remoteEndPoint = new IPEndPoint(IPAddress.Any, 0); // Open to receiving from anyone initially
                _cts = new CancellationTokenSource();
                IsConnected = true;

                ConnectionStateChanged?.Invoke(true);
                _ = ReceiveLoopAsync(_cts.Token);
            }
            catch (Exception ex)
            {
                ErrorRaised?.Invoke($"[UDP Error] {ex.Message}");
                Stop();
            }
            return Task.CompletedTask;
        }

        private async Task ReceiveLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested && IsConnected)
                {
                    var result = await _udpClient.ReceiveAsync(token);
                    _remoteEndPoint = result.RemoteEndPoint; // Store last sender for replying
                    DataReceived?.Invoke(result.Buffer);
                }
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                ErrorRaised?.Invoke($"[UDP Receive Error] {ex.Message}");
            }
        }

        public async Task SendAsync(byte[] data)
        {
            if (IsConnected && _remoteEndPoint != null && _remoteEndPoint.Port != 0)
            {
                await _udpClient.SendAsync(data, data.Length, _remoteEndPoint);
            }
            else if (IsConnected)
            {
                // Fallback broadcast or ignore if no remote endpoint is known
                ErrorRaised?.Invoke("[UDP Send Error] No remote endpoint known. Must receive data first or specify target.");
            }
        }

        public void Stop()
        {
            try
            {
                _cts?.Cancel();
                _udpClient?.Close();
            }
            finally
            {
                IsConnected = false;
                ConnectionStateChanged?.Invoke(false);
            }
        }

        public void Dispose() => Stop();
    }
}
