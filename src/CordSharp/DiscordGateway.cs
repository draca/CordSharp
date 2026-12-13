using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.Logging;
using Newtonsoft.Json;

namespace CordSharp
{
    internal class DiscordGateway
    {
        private readonly IDiscordClient client;

        /// <summary>Whose sequence number goes into the packets</summary>
        internal IDiscordClient Client => client;
        private readonly object clientWebSocketLock = new();
        private readonly IDiscordLogger logger;
        private ClientWebSocket clientWebSocket = new();

        public DiscordGateway(IDiscordClient client, IDiscordLogger logger,
            EventHandler<WebSocketCloseStatus>? disconnectCallback)
        {
            this.logger = logger;
            this.client = client;
            DisconnectCallback += disconnectCallback;
        }

        private event EventHandler<WebSocketCloseStatus> DisconnectCallback;

        public WebSocketState GetState()
        {
            return clientWebSocket?.State ?? WebSocketState.None;
        }

        public void Connect(Uri uri, CancellationToken cancellationToken)
        {
            ClientWebSocket newSocket = new();
            ClientWebSocket oldSocket;
            lock (clientWebSocketLock)
            {
                oldSocket = clientWebSocket;
                clientWebSocket = newSocket;
            }

            // Replacing the socket: drop the old one so it doesn't linger. Its pending Receive fails, but
            // HandleDisconnect ignores sockets that are no longer current, so no disconnect is reported for it.
            try
            {
                oldSocket?.Abort();
                oldSocket?.Dispose();
            }
            catch (Exception ex)
            {
                _ = logger.WriteLog($"Disposing old websocket failed: {ex.Message}", LogLevel.Debug);
            }

            newSocket.ConnectAsync(uri, cancellationToken).GetAwaiter().GetResult();
        }

        /// <summary>
        ///     Reports a disconnect, but only if <paramref name="socket" /> is still the current socket.
        /// </summary>
        private void HandleDisconnect(ClientWebSocket socket)
        {
            WebSocketCloseStatus closeStatus;
            lock (clientWebSocketLock)
            {
                if (clientWebSocket == null || !ReferenceEquals(clientWebSocket, socket))
                {
                    return;
                }

                closeStatus = clientWebSocket.CloseStatus ?? WebSocketCloseStatus.Empty;
                clientWebSocket = null;
            }

            try
            {
                socket.Abort();
                socket.Dispose();
            }
            catch
            {
            }

            // Invoked outside the lock so the callback can't deadlock against Connect/Disconnect
            DisconnectCallback?.Invoke(this, closeStatus);
        }

        public async ValueTask<byte[]> Receive(CancellationToken cancellationToken)
        {
            byte[] buffer = new byte[1000];
            List<byte> bytes = new();
            ArraySegment<byte> mem = new(buffer);

            ClientWebSocket socket = clientWebSocket;
            if (socket == null || socket.State != WebSocketState.Open)
            {
                return null;
            }

            try
            {
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(mem, cancellationToken);

                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        // A normal server close doesn't throw, so report it here or nobody ever hears about it
                        _ = logger.WriteLog(
                            $"Websocket closed by server: {result.CloseStatus} {result.CloseStatusDescription}",
                            LogLevel.Debug);
                        HandleDisconnect(socket);
                        return null;
                    }

                    bytes.AddRange(mem.AsSpan(..result.Count));
                } while (!result.EndOfMessage);
            }
            catch (Exception ex)
            {
                if (cancellationToken.IsCancellationRequested || !ReferenceEquals(socket, clientWebSocket))
                {
                    // Deliberate cancel or the socket was replaced: not a disconnect of the current connection
                    _ = logger.WriteLog($"Websocket receive stopped: {ex.Message}", LogLevel.Debug);
                    return null;
                }

                LogSocketError("receive", ex);
                HandleDisconnect(socket);
                return null;
            }

            return bytes.ToArray();
        }

        /// <summary>
        ///     Remote drops (connection reset, close without handshake) are routine and get reconnected, so they are
        ///     logged as a one line debug message. Anything else is unexpected and keeps its stack trace.
        /// </summary>
        private void LogSocketError(string operation, Exception ex)
        {
            if (ex is WebSocketException wsEx)
            {
                _ = logger.WriteLog($"Websocket {operation} failed ({wsEx.WebSocketErrorCode}): {wsEx.Message}",
                    LogLevel.Debug);
                return;
            }

            _ = logger.WriteLog(ex.ToString(), LogLevel.Error);
        }

        /// <summary>
        ///     Drops the current connection without a close handshake and reports it as a disconnect. Unlike a clean
        ///     close (1000) this keeps the session resumable. Used when the connection is dead but still looks open.
        /// </summary>
        public void Abort()
        {
            ClientWebSocket socket;
            lock (clientWebSocketLock)
            {
                socket = clientWebSocket;
            }

            if (socket != null)
            {
                HandleDisconnect(socket);
            }
        }

        public void Disconnect(CancellationToken cancellationToken)
        {
            ClientWebSocket socket;
            lock (clientWebSocketLock)
            {
                socket = clientWebSocket;
            }

            if (socket == null)
            {
                return;
            }

            if (socket.State == WebSocketState.Open || socket.State == WebSocketState.CloseReceived)
            {
                // Bounded: a half dead connection would otherwise block until the TCP timeout
                using CancellationTokenSource timeout =
                    CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Disconnecting", timeout.Token).GetAwaiter()
                        .GetResult();
                }
                catch (Exception ex)
                {
                    _ = logger.WriteLog($"Websocket close failed, aborting: {ex.Message}", LogLevel.Debug);
                    socket.Abort();
                }
            }
            else if (socket.State != WebSocketState.Closed)
            {
                socket.Abort();
            }
        }

        public bool SendPacket<oType>(oType packet, CancellationToken cancellationToken)
        {
            string content = JsonConvert.SerializeObject(packet, Formatting.None);
            byte[] responseBytes = Encoding.UTF8.GetBytes(content);
            return SendPacket(responseBytes, cancellationToken, WebSocketMessageType.Text);
        }

        public bool SendPacket<oType>(GatewayPacketD<oType> packet, CancellationToken cancellationToken)
        {
            packet.s = client.GetSequenceNumber();
            return SendPacket<GatewayPacketD<oType>>(packet, cancellationToken);
        }

        public bool SendPacket(byte[] data, CancellationToken cancellationToken, WebSocketMessageType type)
        {
            ReadOnlyMemory<byte> memBuffer = new(data);

            if (GetState() != WebSocketState.Open)
            {
                return false;
            }

            if (DiscordConstants.GateWayMaxPacketSize <= data.Length)
            {
                return false;
            }

            ClientWebSocket socket = null;
            bool failed = false;
            bool sent = false;
            lock (clientWebSocketLock)
            {
                try
                {
                    socket = clientWebSocket;
                    if (socket == null)
                    {
                        return false;
                    }

                    socket.SendAsync(memBuffer, type, WebSocketMessageFlags.EndOfMessage, cancellationToken)
                        .GetAwaiter().GetResult();
                    sent = true;
                }
                catch (Exception ex)
                {
                    LogSocketError("send", ex);
                    failed = !cancellationToken.IsCancellationRequested;
                }
            }

            if (failed)
            {
                HandleDisconnect(socket);
                return false;
            }

            return sent;
        }
    }
}