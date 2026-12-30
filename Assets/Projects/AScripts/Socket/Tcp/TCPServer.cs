using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using MTFrame.MTEvent;
using UnityEngine;

/// <summary>通用 TCP 服务端。地址发现由同场景 UDPReceive 通过广播完成。</summary>
public sealed class TCPServer : MonoBehaviour
{
    public static TCPServer Instance;
    [SerializeField] private int port = 9512;
    [SerializeField] private bool persistAcrossScenes = true;
    [SerializeField, Min(0.5f)] private float heartbeatIntervalSeconds = 5f;
    [SerializeField] private bool logNetworkState = true;
    private TcpListener listener;
    private Thread listenerThread;
    private Timer heartbeatTimer;
    private volatile bool running;
    private readonly ConcurrentDictionary<TcpClient, ClientState> clients = new ConcurrentDictionary<TcpClient, ClientState>();
    private readonly object queueLock = new object();
    private readonly Queue<string> messages = new Queue<string>();

    private sealed class ClientState { public TcpClient Client; public readonly List<byte> Buffer = new List<byte>(); public ClientState(TcpClient client) { Client = client; } }
    private void Awake() { if (Instance != null && Instance != this) { Destroy(this); return; } Instance = this; if (persistAcrossScenes) DontDestroyOnLoad(gameObject); }
    private void Start() { StartServer(); }
    public void StartServer()
    {
        if (running) return;
        try
        {
            listener = new TcpListener(IPAddress.Any, port); listener.Start(); running = true;
            listenerThread = new Thread(ListenLoop) { IsBackground = true, Name = "OBYFrame-TCPServer" }; listenerThread.Start();
            heartbeatTimer = new Timer(_ => SendToAll("HEARTBEAT"), null, (int)(heartbeatIntervalSeconds * 1000f), (int)(heartbeatIntervalSeconds * 1000f));
            if (logNetworkState) Debug.Log("[TCPServer] 已监听 TCP 端口：" + port, this);
        }
        catch (Exception exception) { Debug.LogError("[TCPServer] 启动失败：" + exception.Message, this); StopServer(); }
    }
    private void ListenLoop()
    {
        while (running)
        {
            try
            {
                TcpClient client = listener.AcceptTcpClient();
                ClientState state = new ClientState(client);
                if (!clients.TryAdd(client, state)) { client.Close(); continue; }
                new Thread(() => ClientLoop(state)) { IsBackground = true, Name = "OBYFrame-TCPPeer" }.Start();
            }
            catch (SocketException) { if (running) Thread.Sleep(50); }
            catch (Exception exception) { if (running) Debug.LogWarning("[TCPServer] 接入失败：" + exception.Message, this); }
        }
    }
    private void ClientLoop(ClientState state)
    {
        byte[] buffer = new byte[4096];
        try
        {
            NetworkStream stream = state.Client.GetStream();
            while (running && state.Client.Connected)
            {
                int count = stream.Read(buffer, 0, buffer.Length); if (count <= 0) break;
                for (int i = 0; i < count; i++) state.Buffer.Add(buffer[i]);
                ProcessFrames(state);
            }
        }
        catch (Exception exception) { if (running && logNetworkState) Debug.LogWarning("[TCPServer] 客户端通信失败：" + exception.Message, this); }
        finally { ClientState removed; clients.TryRemove(state.Client, out removed); try { state.Client.Close(); } catch (Exception) { } }
    }
    private void ProcessFrames(ClientState state)
    {
        while (state.Buffer.Count >= 4)
        {
            int length = BitConverter.ToInt32(state.Buffer.GetRange(0, 4).ToArray(), 0);
            if (length < 0 || length > 1024 * 1024) { state.Buffer.Clear(); return; }
            if (state.Buffer.Count < length + 4) return;
            string message = Encoding.UTF8.GetString(state.Buffer.GetRange(4, length).ToArray()); state.Buffer.RemoveRange(0, length + 4);
            if (!string.Equals(message, "HEARTBEAT", StringComparison.Ordinal)) lock (queueLock) { messages.Enqueue(message); }
        }
    }
    public void SendToAll(string message)
    {
        if (message == null) return;
        byte[] payload = Encoding.UTF8.GetBytes(message); byte[] frame = new byte[payload.Length + 4];
        Buffer.BlockCopy(BitConverter.GetBytes(payload.Length), 0, frame, 0, 4); Buffer.BlockCopy(payload, 0, frame, 4, payload.Length);
        foreach (TcpClient client in clients.Keys)
        {
            try { NetworkStream stream = client.GetStream(); lock (stream) stream.Write(frame, 0, frame.Length); }
            catch (Exception) { ClientState removed; clients.TryRemove(client, out removed); try { client.Close(); } catch (Exception) { } }
        }
    }
    private void Update()
    {
        string message = null; lock (queueLock) { if (messages.Count > 0) message = messages.Dequeue(); }
        if (string.IsNullOrEmpty(message)) return;
        DataClass data; if (!ClassToJson.TryParseEnvelope(message, out data)) return;
        EventParamete parameter = new EventParamete(); parameter.AddParameter(data.classJson);
        EventManager.TriggerEvent(GenericEventEnumType.Generic, data.className, parameter);
    }
    public void StopServer()
    {
        running = false; if (heartbeatTimer != null) { heartbeatTimer.Dispose(); heartbeatTimer = null; }
        if (listener != null) { try { listener.Stop(); } catch (Exception) { } listener = null; }
        foreach (TcpClient client in clients.Keys) { try { client.Close(); } catch (Exception) { } }
        clients.Clear();
        if (listenerThread != null && listenerThread.IsAlive && Thread.CurrentThread != listenerThread) listenerThread.Join(250);
        listenerThread = null;
    }
    private void OnDestroy() { StopServer(); if (Instance == this) Instance = null; }
    private void OnApplicationQuit() { StopServer(); }
    private void OnValidate() { port = Mathf.Clamp(port, 1, 65535); heartbeatIntervalSeconds = Mathf.Max(0.5f, heartbeatIntervalSeconds); }
}
