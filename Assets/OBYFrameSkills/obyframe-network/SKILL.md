---
name: obyframe-network
description: 接入 OBYFrame 的 UDP 发现和 TCP 消息传输，排查连接、数据封装和线程问题。
---

# obyframe-network

> 工程内路径 `Assets/OBYFrameSkills/obyframe-network/SKILL.md` · [模块索引](../README.md)

## 用途

提供通用 UDP 信封、UDP 广播发现、TCP 地址发现和长度前缀 TCP 通信。

## 源码位置

- `Assets/Projects/AScripts/MainScripts/DataClass.cs`
- `Assets/Projects/AScripts/Socket/UDP/UDPReceive.cs`
- `Assets/Projects/AScripts/Socket/UDP/UDPSend.cs`
- `Assets/Projects/AScripts/Socket/Tcp/TCPClient.cs`
- `Assets/Projects/AScripts/Socket/Tcp/TCPServer.cs`

## 消息格式

业务数据通过 `DataClass` 的 `className`、`classJson` 封装。使用 `ClassToJson.CreateData`、`ClassToJson.GetJson`、`ClassToJson.TryParseEnvelope`。通用发现使用 `ClassEnum.HeartbeatData` 和 `HeartbeatData` 的 `Discover`、`Offer`、`Ping`、`Pong`。

## 连接流程

启用广播发现时，客户端 `UDPSend` 广播 Discover。允许响应发现的服务端 `UDPReceive` 返回包含 TCP 端口的 Offer。客户端需在 `TCPClient.Start` 前准备好 `UDPReceive.Instance`，以便订阅 `MessageReceived`。收到 Offer 后使用消息来源地址和有效端口建立 TCP 连接。若项目采用固定地址，可直接使用 `TCPClient.ConnectToServer`。

TCP 使用 4 字节长度前缀，业务消息使用 DataClass。跨平台对接时核对长度字段字节序、UTF-8 编码和消息类型。

## 常见错误

UDP/TCP 端口占用、广播被防火墙阻断、把具体游戏数据写入通用 UDP、跨线程直接调用 Unity API。

## 兼容已有双端 UDP 协议

保留旧消息枚举数值、端口方向和事件类型。重建监听套接字时丢弃旧队列，正常切换端口时保留未过期的对端。用最近一次有效消息的时间判断超时，暂停、禁用或超时时清理连接。切换后核对回执的版本标识和实际配置是否与本次请求一致。

## 测试

双端项目在隔离配置下验证默认端口、运行时同时更换两个端口、断开一端超过心跳超时、重新连接和恢复原端口。测试地址留在隔离环境中。

同网段启动服务端和客户端，确认收到 Discover/Offer，确认 TCP 连接建立，再发送一个 `UdpSceneName` 或 `MsgData` 信封并检查事件分发。
