using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace TtsStreamSupporter.Services;

public class TwitchConnection : ConnectionBase
{
    private const string TwitchIrcHost = "irc.chat.twitch.tv";
    private const int TwitchIrcSslPort = 6697;
    private const int TwitchIrcPlainPort = 6667;

    // Без UTF-8 BOM! Иначе StreamWriter добавляет \uFEFF перед первой строкой "CAP REQ",
    // и Twitch отклоняет её как "421 \uFEFFCAP :Unknown command", отключая все IRC-теги (включая custom-reward-id).
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private TcpClient? _client;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private string? _channelName;

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private CancellationTokenSource? _cts;
    private Task? _lifecycleTask;
    private volatile bool _shouldReconnect;
    private DateTime _lastMessageReceivedUtc = DateTime.UtcNow;
    public static TwitchConnection? Instance { get; private set; }

    public TwitchConnection()
    {
        Instance = this;
    }

    public event Action<ChatMessageReceived>? MessageReceived;
    public event Action<string, string, string>? CustomRewardReceived;
    public event Action<string, string>? HighlightedMessageReceived;

    public async Task ReconnectAsync(string? channelName)
    {
        Disconnect();
        await ConnectAsync(channelName);
    }

    public override async Task<bool> CheckHealthAsync(CancellationToken ct = default)
    {
        if (State != ConnectionState.Connected || _client == null || !_client.Connected || _writer == null || _reader == null)
        {
            return false;
        }

        var elapsed = DateTime.UtcNow - _lastMessageReceivedUtc;
        if (elapsed < TimeSpan.FromSeconds(30))
        {
            return true;
        }

        // Если данных не было больше 30 секунд — отправляем PING и проверяем ответ сервера
        var lastReceivedBeforePing = _lastMessageReceivedUtc;
        try
        {
            await SendRawLineAsync("PING :tmi.twitch.tv", ct);

            var startWait = DateTime.UtcNow;
            while (DateTime.UtcNow - startWait < TimeSpan.FromSeconds(5))
            {
                if (ct.IsCancellationRequested || _client == null || !_client.Connected)
                    return false;

                if (_lastMessageReceivedUtc > lastReceivedBeforePing)
                {
                    return true;
                }

                await Task.Delay(250, ct);
            }

            return false;
        }
        catch (Exception ex)
        {
            Log.Warning("Ошибка при проверке связи с Twitch: {Error}", ex.Message);
            return false;
        }
    }

    public async Task ConnectAsync(string? channelName)
    {
        if (string.IsNullOrWhiteSpace(channelName))
        {
            Log.Warning("[Twitch] Не указан ник канала Twitch для подключения.");
            SetState(ConnectionState.Failed);
            return;
        }

        string normalizedChannel = channelName
            .Trim()
            .TrimStart('#')
            .ToLowerInvariant();

        if (State == ConnectionState.Connected && _channelName == normalizedChannel)
        {
            Log.Information("[Twitch] Канал #{Channel} уже подключён.", _channelName);
            return;
        }

        // Завершаем предыдущее подключение, если оно было
        Disconnect();

        _channelName = normalizedChannel;
        _shouldReconnect = true;
        _cts = new CancellationTokenSource();

        SetState(ConnectionState.Connecting);
        Log.Information("[Twitch] Запуск подключения к каналу #{Channel}...", _channelName);

        // Пытаемся подключиться один раз сразу
        bool initialConnected = await TryConnectInternalAsync(_cts.Token);
        if (initialConnected)
        {
            SetState(ConnectionState.Connected);
            Log.Information("[Twitch] Подключение к Twitch #{Channel} успешно завершено.", _channelName);
        }
        else
        {
            SetState(ConnectionState.Connecting);
            Log.Warning("[Twitch] Не удалось сразу подключиться к Twitch #{Channel}. Запуск автоматического переподключения в фоне...", _channelName);
        }

        _lifecycleTask = Task.Run(() => ConnectionLifecycleAsync(_cts.Token));
    }

    public void Disconnect()
    {
        _shouldReconnect = false;

        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch
        {
        }

        _cts = null;

        CloseSocketAndStreams();
        SetState(ConnectionState.Disconnected);

        Log.Information("Отключились от Twitch.");
    }

    private async Task ConnectionLifecycleAsync(CancellationToken ct)
    {
        int reconnectDelaySec = 2;
        const int maxReconnectDelaySec = 30;

        while (_shouldReconnect && !ct.IsCancellationRequested)
        {
            try
            {
                // 1. Если не подключены — пытаемся подключиться с повторами
                while (_shouldReconnect && !ct.IsCancellationRequested && (_client == null || !_client.Connected || _reader == null))
                {
                    SetState(ConnectionState.Connecting);
                    Log.Information("Попытка переподключения к Twitch #{Channel} через {Delay} сек...", _channelName, reconnectDelaySec);

                    await Task.Delay(TimeSpan.FromSeconds(reconnectDelaySec), ct);

                    if (!_shouldReconnect || ct.IsCancellationRequested)
                        break;

                    bool ok = await TryConnectInternalAsync(ct);
                    if (ok)
                    {
                        reconnectDelaySec = 2;
                        SetState(ConnectionState.Connected);
                        Log.Information("Успешно переподключились к Twitch #{Channel}.", _channelName);
                        break;
                    }

                    reconnectDelaySec = Math.Min(reconnectDelaySec * 2, maxReconnectDelaySec);
                }

                if (!_shouldReconnect || ct.IsCancellationRequested)
                    break;

                // 2. Мы подключены — запускаем мониторинг heartbeat и читаем сообщения
                using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var heartbeatTask = Task.Run(() => HeartbeatLoopAsync(sessionCts), sessionCts.Token);

                try
                {
                    await ReadLoopAsync(sessionCts.Token);
                }
                finally
                {
                    sessionCts.Cancel();
                    try { await heartbeatTask; } catch { }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Ошибка в цикле подключения Twitch");
            }
            finally
            {
                CloseSocketAndStreams();
            }

            if (_shouldReconnect && !ct.IsCancellationRequested)
            {
                SetState(ConnectionState.Connecting);
                Log.Warning("Соединение с Twitch #{Channel} потеряно. Подготовка к переподключению...", _channelName);
            }
        }

        CloseSocketAndStreams();
        if (State != ConnectionState.Disconnected)
        {
            SetState(ConnectionState.Disconnected);
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        _lastMessageReceivedUtc = DateTime.UtcNow;

        while (_shouldReconnect && !ct.IsCancellationRequested && _reader != null)
        {
            string? message;
            try
            {
                message = await _reader.ReadLineAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Warning("Ошибка при чтении из сокета Twitch #{Channel}: {Error}", _channelName, ex.Message);
                break;
            }

            if (message == null)
            {
                Log.Warning("Соединение с Twitch #{Channel} закрыто сервером.", _channelName);
                break;
            }

            _lastMessageReceivedUtc = DateTime.UtcNow;

            ProcessRawIrcLine(message, out string? pongArg, out bool reconnectRequested);

            if (pongArg != null)
            {
                await SendRawLineAsync($"PONG {pongArg}", ct);
                continue;
            }

            if (reconnectRequested)
            {
                Log.Information("[Twitch] Сервер Twitch запросил RECONNECT. Переподключение...");
                break;
            }
        }
    }

    public void ProcessRawIrcLine(string message, out string? pongArg, out bool reconnectRequested)
    {
        pongArg = null;
        reconnectRequested = false;

        ReadOnlySpan<char> rawSpan = message.AsSpan();
        ReadOnlySpan<char> tagsSpan = default;

        if (rawSpan.StartsWith("@"))
        {
            int spaceAfterTags = rawSpan.IndexOf(' ');
            if (spaceAfterTags == -1)
                return;

            tagsSpan = rawSpan.Slice(1, spaceAfterTags - 1);
            rawSpan = rawSpan.Slice(spaceAfterTags + 1).TrimStart(' ');
        }

        if (rawSpan.StartsWith("PING", StringComparison.OrdinalIgnoreCase))
        {
            pongArg = rawSpan.Length > 5 ? rawSpan.Slice(5).ToString() : ":tmi.twitch.tv";
            return;
        }

        if (rawSpan.StartsWith(":tmi.twitch.tv RECONNECT", StringComparison.OrdinalIgnoreCase) ||
            rawSpan.Equals("RECONNECT", StringComparison.OrdinalIgnoreCase))
        {
            reconnectRequested = true;
            return;
        }

        ReadOnlySpan<char> prefixSpan = default;
        ReadOnlySpan<char> commandAndParams = rawSpan;
        if (commandAndParams.StartsWith(":"))
        {
            int spaceAfterPrefix = commandAndParams.IndexOf(' ');
            if (spaceAfterPrefix == -1)
                return;

            prefixSpan = commandAndParams.Slice(1, spaceAfterPrefix - 1);
            commandAndParams = commandAndParams.Slice(spaceAfterPrefix + 1).TrimStart(' ');
        }

        int spaceAfterCmd = commandAndParams.IndexOf(' ');
        ReadOnlySpan<char> commandSpan = spaceAfterCmd == -1
            ? commandAndParams
            : commandAndParams.Slice(0, spaceAfterCmd);
        ReadOnlySpan<char> paramsSpan = spaceAfterCmd == -1
            ? default
            : commandAndParams.Slice(spaceAfterCmd + 1);

        if (commandSpan.Equals("CAP", StringComparison.OrdinalIgnoreCase))
        {
            if (paramsSpan.Contains("ACK", StringComparison.OrdinalIgnoreCase))
            {
                Log.Information("[Twitch] IRC теги успешно активированы (CAP ACK).");
            }
            else
            {
                Log.Warning("[Twitch] Ответ CAP от сервера: {Params}", paramsSpan.ToString());
            }
            return;
        }

        if (commandSpan.Equals("421", StringComparison.OrdinalIgnoreCase))
        {
            Log.Warning("[Twitch] Сервер отклонил неизвестную IRC-команду: {Message}", rawSpan.ToString());
            return;
        }

        if (commandSpan.Equals("NOTICE", StringComparison.OrdinalIgnoreCase))
        {
            Log.Warning("[Twitch] NOTICE #{Channel}: {Message}", _channelName, rawSpan.ToString());
            return;
        }

        if (commandSpan.Equals("PRIVMSG", StringComparison.OrdinalIgnoreCase) ||
            commandSpan.Equals("USERNOTICE", StringComparison.OrdinalIgnoreCase))
        {
            bool isPrivMsg = commandSpan.Equals("PRIVMSG", StringComparison.OrdinalIgnoreCase);
            ParseMessage(tagsSpan, prefixSpan, paramsSpan, isPrivMsg);
        }
    }

    private async Task HeartbeatLoopAsync(CancellationTokenSource sessionCts)
    {
        var ct = sessionCts.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);

                var elapsed = DateTime.UtcNow - _lastMessageReceivedUtc;

                // Если уже более 60 секунд нет сообщений, отправляем PING серверу
                if (elapsed >= TimeSpan.FromSeconds(60))
                {
                    await SendRawLineAsync("PING :tmi.twitch.tv", ct);
                }

                // Если прошло более 90 секунд и сервер так и не ответил — сокет завис
                if (elapsed >= TimeSpan.FromSeconds(90))
                {
                    Log.Warning("Таймаут соединения с Twitch #{Channel} (нет активности более 90 сек). Принудительный сброс сокета...", _channelName);
                    try { sessionCts.Cancel(); } catch { }
                    CloseSocketAndStreams();
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Warning("Ошибка в heartbeat Twitch: {Error}", ex.Message);
                try { sessionCts.Cancel(); } catch { }
                CloseSocketAndStreams();
                break;
            }
        }
    }

    private async Task SendRawLineAsync(string line, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            if (_writer != null)
            {
                await _writer.WriteLineAsync(line.AsMemory(), ct);
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<bool> TryConnectInternalAsync(CancellationToken ct)
    {
        CloseSocketAndStreams();

        int[] portsToTry = { TwitchIrcSslPort, TwitchIrcPlainPort };

        foreach (int port in portsToTry)
        {
            if (ct.IsCancellationRequested)
                return false;

            try
            {
                var client = new TcpClient();
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                try
                {
                    client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
                    client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5);
                    client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
                }
                catch { }

                Log.Information("[Twitch] Попытка TCP соединения с {Host}:{Port}...", TwitchIrcHost, port);
                await client.ConnectAsync(TwitchIrcHost, port, ct);
                Log.Information("[Twitch] TCP сокет открыт на порту {Port}. Настройка потоков...", port);

                Stream stream = client.GetStream();
                if (port == TwitchIrcSslPort)
                {
                    Log.Information("[Twitch] Выполнение SSL/TLS рукопожатия с {Host}...", TwitchIrcHost);
                    var sslStream = new SslStream(stream, false);
                    await sslStream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                    {
                        TargetHost = TwitchIrcHost
                    }, ct);
                    stream = sslStream;
                    Log.Information("[Twitch] SSL/TLS шифрование успешно установлено.");
                }

                var reader = new StreamReader(stream, Utf8NoBom);
                var writer = new StreamWriter(stream, Utf8NoBom)
                {
                    NewLine = "\r\n",
                    AutoFlush = true
                };

                string anonymousNick = $"justinfan{Random.Shared.Next(10000, 99999)}";
                Log.Information("[Twitch] Авторизация анонимным ником {Nick} и вход в #{Channel}...", anonymousNick, _channelName);

                await _writeLock.WaitAsync(ct);
                try
                {
                    await writer.WriteLineAsync("CAP REQ :twitch.tv/tags twitch.tv/commands".AsMemory(), ct);
                    await writer.WriteLineAsync("PASS SCHMOOPIIE".AsMemory(), ct);
                    await writer.WriteLineAsync($"NICK {anonymousNick}".AsMemory(), ct);
                    await writer.WriteLineAsync($"JOIN #{_channelName}".AsMemory(), ct);
                }
                finally
                {
                    _writeLock.Release();
                }

                _client = client;
                _reader = reader;
                _writer = writer;
                _lastMessageReceivedUtc = DateTime.UtcNow;

                Log.Information("[Twitch] Успешно подключились к IRC Twitch #{Channel} через порт {Port}{Ssl}",
                    _channelName, port, port == TwitchIrcSslPort ? " (SSL)" : "");
                return true;
            }
            catch (OperationCanceledException)
            {
                CloseSocketAndStreams();
                return false;
            }
            catch (Exception ex)
            {
                Log.Warning("[Twitch] Не удалось подключиться к Twitch #{Channel} через порт {Port}: {Error}",
                    _channelName, port, ex.Message);
                CloseSocketAndStreams();
            }
        }

        return false;
    }

    private void CloseSocketAndStreams()
    {
        try { _client?.Client?.Close(0); } catch { }
        try { _writer?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }
        try { _client?.Close(); _client?.Dispose(); } catch { }

        _writer = null;
        _reader = null;
        _client = null;
    }

    private void ParseMessage(
        ReadOnlySpan<char> tagsSpan,
        ReadOnlySpan<char> prefixSpan,
        ReadOnlySpan<char> paramsSpan,
        bool isPrivMsg = true)
    {
        int colonIndex = paramsSpan.IndexOf(" :", StringComparison.Ordinal);
        if (colonIndex == -1 && isPrivMsg)
        {
            return;
        }

        string text = colonIndex == -1
            ? string.Empty
            : paramsSpan.Slice(colonIndex + 2).ToString();

        if (text.Length >= 9 &&
            text.StartsWith("\u0001ACTION ", StringComparison.Ordinal) &&
            text.EndsWith('\u0001'))
        {
            text = text[8..^1];
        }

        bool isHighlighted = false;
        string? customRewardId = null;
        string? displayName = null;
        string? loginTag = null;

        if (!tagsSpan.IsEmpty)
        {
            ParseIrcTags(tagsSpan, out isHighlighted, out customRewardId, out displayName, out loginTag);
        }

        string username = string.Empty;
        int exclamationMark = prefixSpan.IndexOf('!');
        if (exclamationMark > 0)
        {
            username = prefixSpan.Slice(0, exclamationMark).ToString();
        }
        else if (!string.IsNullOrWhiteSpace(displayName))
        {
            username = displayName;
        }
        else if (!string.IsNullOrWhiteSpace(loginTag))
        {
            username = loginTag;
        }

        if (string.IsNullOrWhiteSpace(username))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(customRewardId))
        {
            Log.Information(
                "[Twitch] Награда за баллы канала от {User} (ID: {RewardId}): {Message}",
                username,
                customRewardId,
                text);

            try
            {
                CustomRewardReceived?.Invoke(customRewardId, username, text);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[Twitch] Ошибка обработчика CustomRewardReceived");
            }
        }
        else if (isHighlighted)
        {
            Log.Information(
                "[Twitch] Выделенное сообщение от {User}: {Message}",
                username,
                text);

            try
            {
                HighlightedMessageReceived?.Invoke(username, text);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[Twitch] Ошибка обработчика HighlightedMessageReceived");
            }
        }

        if (!isPrivMsg && string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            MessageReceived?.Invoke(
                new ChatMessageReceived
                {
                    Username = username,
                    Message = text,
                    Platform = "Twitch",
                    IsDirectTwitchIrc = true,
                    IsHighlightedMessage = isHighlighted,
                    CustomRewardId = customRewardId
                });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[Twitch] Ошибка обработчика MessageReceived");
        }
    }

    private static void ParseIrcTags(
        ReadOnlySpan<char> tagsSpan,
        out bool isHighlighted,
        out string? customRewardId,
        out string? displayName,
        out string? loginTag)
    {
        isHighlighted = false;
        customRewardId = null;
        displayName = null;
        loginTag = null;

        while (!tagsSpan.IsEmpty)
        {
            int semicolon = tagsSpan.IndexOf(';');
            ReadOnlySpan<char> pair = semicolon == -1
                ? tagsSpan
                : tagsSpan.Slice(0, semicolon);

            int eq = pair.IndexOf('=');
            if (eq > 0)
            {
                ReadOnlySpan<char> key = pair.Slice(0, eq);
                ReadOnlySpan<char> val = pair.Slice(eq + 1);

                if (!val.IsEmpty)
                {
                    if (key.Equals("msg-id", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.Equals("highlighted-message", StringComparison.OrdinalIgnoreCase))
                        {
                            isHighlighted = true;
                        }
                    }
                    else if (key.Equals("custom-reward-id", StringComparison.OrdinalIgnoreCase))
                    {
                        string trimmed = UnescapeTagValue(val).Trim();
                        if (!string.IsNullOrEmpty(trimmed))
                        {
                            customRewardId = trimmed;
                        }
                    }
                    else if (key.Equals("display-name", StringComparison.OrdinalIgnoreCase))
                    {
                        displayName = UnescapeTagValue(val);
                    }
                    else if (key.Equals("login", StringComparison.OrdinalIgnoreCase))
                    {
                        loginTag = UnescapeTagValue(val);
                    }
                }
            }

            if (semicolon == -1)
                break;

            tagsSpan = tagsSpan.Slice(semicolon + 1);
        }
    }

    private static string UnescapeTagValue(ReadOnlySpan<char> value)
    {
        if (value.IndexOf('\\') == -1)
        {
            return value.ToString();
        }

        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length)
            {
                i++;
                sb.Append(value[i] switch
                {
                    ':' => ';',
                    's' => ' ',
                    '\\' => '\\',
                    'r' => '\r',
                    'n' => '\n',
                    var c => c
                });
            }
            else
            {
                sb.Append(value[i]);
            }
        }

        return sb.ToString();
    }
}