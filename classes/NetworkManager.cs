using System;
using System.Threading.Tasks;

namespace WinFormsApp2.classes
{
    public class NetworkManager
    {
        private static readonly Lazy<NetworkManager> _instance = new(() => new NetworkManager());
        public static NetworkManager Instance => _instance.Value;

        public TcpClientService Client => TcpClientService.Instance;
        public bool IsConnected => Client.IsConnected;
        public bool IsAuthenticated => Client.IsAuthenticated;

        public Task AuthenticateAsync(string password, CancellationToken cancellationToken = default)
        {
            if (!UserSession.IsLoggedIn)
                throw new InvalidOperationException("Sign in before authenticating the server connection.");

            return Client.AuthenticateAsync(UserSession.Email, password, cancellationToken);
        }

        public event Action<bool, string>? ConnectionStatusChanged
        {
            add => Client.ConnectionStatusChanged += value;
            remove => Client.ConnectionStatusChanged -= value;
        }

        public event Action<NetworkMessage>? StructuredMessageReceived
        {
            add => Client.StructuredMessageReceived += value;
            remove => Client.StructuredMessageReceived -= value;
        }

        public event Action<string>? MessageReceived
        {
            add => Client.MessageReceived += value;
            remove => Client.MessageReceived -= value;
        }

        private NetworkManager() { }

        public Task ConnectAsync(string ip = "127.0.0.1", int port = 5000)
             => Client.ConnectAsync(ip, port);

        public Task ConnectAsync(string ip, int port, CancellationToken cancellationToken)
            => Client.ConnectAsync(ip, port, cancellationToken);

        public Task DisconnectAsync()
            => Client.DisconnectAsync();

        public Task ReconnectAsync()
            => Client.ReconnectAsync();

        public Task<NetworkMessage> RequestAsync(NetworkMessage message, CancellationToken cancellationToken = default)
            => Client.RequestAsync(message, cancellationToken);

        public Task SendAsync(NetworkMessage message)
            => Client.SendAsync(message);
    }
}
    