using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using MTFrame.MTEvent;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>通过 UDPReceive 的广播发现结果获得地址，再建立长度前缀 TCP 连接。</summary>
public sealed class TCPClient : MonoBehaviour
{
    public static TCPClient Instance;
    [SerializeField] private int port = 9512;
    [SerializeField] private bool persistAcrossScenes = true;
    [SerializeField, Min(0.5f)] private float reconnectIntervalSeconds = 5f;
    [SerializeField, Min(0.5f)] private float heartbeatIntervalSeconds = 5f;
    [SerializeField] private bool logNetworkState = true;

    public bool IsConnected => isConnected;
    public string ConnectedIp => ip;
    public event Action<bool> ConnectionChanged;
    private readonly object stateLock = new object();
    private readonly object queueLock = new object();
    private readonly Queue<string> messages = new Queue<string>();
    private TcpClient client;
    private NetworkStream stream;
    private Thread receiveThread;
    private Timer heartbeatTimer;
    private Timer reconnectTimer;
    private volatile bool isConnected;
    private volatile bool stopping;
    private string ip;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
        if (persistAcrossScenes) DontDestroyOnLoad(gameObject);
    }
    private void Start()
    {
        if (UDPReceive.Instance != null) UDPReceive.Instance.MessageReceived += OnUdpMessage;
    }
    private void OnUdpMessage(DataClass data, IPEndPoint remote)
    {
        ClassEnum classEnum;
        if (!ClassToJson.TryGetClassEnum(data, out classEnum) || classEnum != ClassEnum.HeartbeatData) return;
        HeartbeatData heartbeat = ClassToJson.Parse<HeartbeatData>(data.classJson);
        if (heartbeat == null || heartbeat.Type != HeartbeatType.Offer || remote == null) return;
        ConnectToServer(remote.Address.ToString(), heartbeat.TcpPort > 0 ? heartbeat.TcpPort : port);
    }
    public void ConnectToServer(string address) { ConnectToServer(address, port); }
    public void ConnectToServer(string address, int targetPort)
    {
        if (string.IsNullOrWhiteSpace(address) || targetPort < 1 || targetPort > 65535) return;
        lock (stateLock)
        {
            if (isConnected && string.Equals(ip, address, StringComparison.OrdinalIgnoreCase)) return;
            ip = address.Trim(); port = targetPort; stopping = false;
            CloseConnection(false);
            try
            {
                client = new TcpClient();
                client.BeginConnect(ip, port, OnConnected, client);
            }
            catch (Exception exception) { ScheduleReconnect(exception.Message); }
        }
    }
    private void OnConnected(IAsyncResult result)
    {
        try
        {
            TcpClient connecting = result.AsyncState as TcpClient;
            connecting.EndConnect(result);
            lock (stateLock)
            {
                if (stopping || connecting != client) { connecting.Close(); return; }
                stream = connecting.GetStream(); isConnected = true;
                receiveThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "OBYFrame-TCPClient" };
                receiveThread.Start();
                heartbeatTimer = new Timer(_ => Send("HEARTBEAT"), null, (int)(heartbeatIntervalSeconds * 1000f), (int)(heartbeatIntervalSeconds * 1000f));
            }
            if (logNetworkState) Debug.Log("[TCPClient] 已连接：" + ip + ":" + port, this);
            if (ConnectionChanged != null) ConnectionChanged(true);
        }
        catch (Exception exception) { ScheduleReconnect(exception.Message); }
    }
    private void ReceiveLoop()
    {
        byte[] buffer = new byte[4096];
        List<byte> pending = new List<byte>();
        try
        {
            while (!stopping && isConnected && stream != null)
            {
                int count = stream.Read(buffer, 0, buffer.Length);
                if (count <= 0) break;
                for (int i = 0; i < count; i++) pending.Add(buffer[i]);
                ProcessFrames(pending);
            }
        }
        catch (Exception exception) { if (!stopping && logNetworkState) Debug.LogWarning("[TCPClient] 接收失败：" + exception.Message, this); }
        finally
        {
            bool shouldReconnect = !stopping;
            CloseConnection(true);
            if (shouldReconnect) ScheduleReconnect("连接断开");
        }
    }
    private void ProcessFrames(List<byte> buffer)
    {
        while (buffer.Count >= 4)
        {
            int length = BitConverter.ToInt32(buffer.GetRange(0, 4).ToArray(), 0);
            if (length < 0 || length > 1024 * 1024) { buffer.Clear(); return; }
            if (buffer.Count < length + 4) return;
            string message = Encoding.UTF8.GetString(buffer.GetRange(4, length).ToArray());
            buffer.RemoveRange(0, length + 4);
            if (!string.Equals(message, "HEARTBEAT", StringComparison.Ordinal)) lock (queueLock) { messages.Enqueue(message); }
        }
    }
    public bool Send(string message)
    {
        if (!isConnected || stream == null || message == null) return false;
        byte[] payload = Encoding.UTF8.GetBytes(message);
        byte[] frame = new byte[payload.Length + 4];
        Buffer.BlockCopy(BitConverter.GetBytes(payload.Length), 0, frame, 0, 4);
        Buffer.BlockCopy(payload, 0, frame, 4, payload.Length);
        try { lock (stateLock) { stream.Write(frame, 0, frame.Length); } return true; }
        catch (Exception exception) { if (logNetworkState) Debug.LogWarning("[TCPClient] 发送失败：" + exception.Message, this); return false; }
    }
    private void Update()
    {
        string message = null;
        lock (queueLock) { if (messages.Count > 0) message = messages.Dequeue(); }
        if (string.IsNullOrEmpty(message)) return;
        DataClass data;
        if (!ClassToJson.TryParseEnvelope(message, out data)) return;
        EventParamete parameter = new EventParamete(); parameter.AddParameter(data.classJson);
        EventManager.TriggerEvent(GenericEventEnumType.Generic, data.className, parameter);
    }
    private void ScheduleReconnect(string reason)
    {
        if (stopping || string.IsNullOrWhiteSpace(ip)) return;
        if (logNetworkState) Debug.LogWarning("[TCPClient] " + reason + "，等待 UDP 重新发现或重连。", this);
        if (reconnectTimer != null) reconnectTimer.Dispose();
        reconnectTimer = new Timer(_ => { if (!stopping) ConnectToServer(ip, port); }, null, (int)(reconnectIntervalSeconds * 1000f), Timeout.Infinite);
    }
    private void CloseConnection(bool notify)
    {
        bool wasConnected = isConnected; isConnected = false;
        if (heartbeatTimer != null) { heartbeatTimer.Dispose(); heartbeatTimer = null; }
        NetworkStream oldStream = stream; stream = null;
        if (oldStream != null) try { oldStream.Close(); } catch (Exception) { }
        TcpClient oldClient = client; client = null;
        if (oldClient != null) try { oldClient.Close(); } catch (Exception) { }
        if (notify && wasConnected && ConnectionChanged != null) ConnectionChanged(false);
    }
    private void OnDestroy()
    {
        stopping = true;
        if (UDPReceive.Instance != null) UDPReceive.Instance.MessageReceived -= OnUdpMessage;
        if (reconnectTimer != null) reconnectTimer.Dispose();
        CloseConnection(false);
        if (Instance == this) Instance = null;
    }
    private void OnApplicationQuit() { stopping = true; CloseConnection(false); }
}
