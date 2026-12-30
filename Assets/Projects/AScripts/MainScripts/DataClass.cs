using UnityEngine;
using MTPanel;

/// <summary>
/// 封装类
/// </summary>
public class DataClass
{
    public string className;
    public string classJson;
    public DataClass() { }
    public DataClass(string str0, string str1)
    {
        className = str0;
        classJson = str1;
    }
}

/// <summary>
/// UDP传输的全部的数据类型枚举
/// </summary>
public enum ClassEnum
{
    UdpGameName,
    GameData,
    OrderData,
    HeartbeatData,
    SettingsData,
    UdpSceneName,
    DrawData,
    TimeData,
    SceneState,
    MsgData,
}

/// <summary>
/// 场景名字
/// </summary>
public class UdpSceneName
{
    public string Scenename;

    public UdpSceneName() { }

    public UdpSceneName(string _Scenename)
    {
        Scenename = _Scenename;
    }
}

/// <summary>兼容旧墙地项目使用的游戏名消息。</summary>
public class UdpGameName
{
    public string GameName;

    public UdpGameName() { }

    public UdpGameName(string gameName)
    {
        GameName = gameName;
    }
}

/// <summary>
/// 游戏选择
/// </summary>
public class GameData
{
    public PanelName panelName;

    public int Times;

    public float Moeny;

    public GameData(){ }

    public GameData(PanelName _panelName,int _Times = -1,float _Moeny = 0)
    {
        panelName = _panelName;
        Times = _Times;
        Moeny = _Moeny;
    }
}

public class MsgData
{
    public string Msg;

    [Newtonsoft.Json.JsonProperty]
    private string color;

    public int Index;

    public MsgData(){ }

    public MsgData(string _Msg,Color _color,int _Index)
    {
        Msg = _Msg;
        color = ColorUtility.ToHtmlStringRGBA(_color);
        Index = _Index;
    }

    public bool GetColor(out Color c)
    {
        return ColorUtility.TryParseHtmlString("#" + color,out c);
    }
}

public class DrawData
{
    public int Index;

    public string ImageBase64;

    public DrawData(){ }

    public DrawData(int _Index,string _ImageBase64)
    {
        Index = _Index;
        ImageBase64 = _ImageBase64;
    }
}

public class TimeData
{
    public int Times;

    public TimeData(){ }

    public TimeData(int _Times)
    {
        Times = _Times;
    }
}

public class SceneState
{
    public string SceneName;

    public PanelName panelName;

    public SceneState(){ }

    public SceneState(string _SceneName,PanelName _panelName)
    {
        SceneName = _SceneName;
        panelName = _panelName;
    }
}

public enum Order
{
    // 兼容已部署的蘑菇成长屋双端，JSON 按数值传输指令。
    下一关 = 0,
    返回首页 = 1,
    获取场景状态 = 2,
}

public class SettingsData
{
    public int Version = 1;
    public string Revision;
    public int ChoosePort;
    public int GamePort;
    public float GameDuration;
    public float QuestionDuration;
    public bool Acknowledgement;
}

public class OrderData
{
    public Order order;

    public OrderData(){ }

    public OrderData(Order _order)
    {
        order = _order;
    }
}

/// <summary>UDP 自动发现和保活消息。它不属于任何具体游戏。</summary>
public enum HeartbeatType
{
    None,
    Discover,
    Offer,
    Ping,
    Pong,
}

public class HeartbeatData
{
    public HeartbeatType Type;
    public int TcpPort;
    public string Address;

    public HeartbeatData() { }

    public HeartbeatData(HeartbeatType type, int tcpPort = 0, string address = "")
    {
        Type = type;
        TcpPort = tcpPort;
        Address = address;
    }
}

/// <summary>
/// 将类转为封装类的json字符串
/// </summary>
public static class ClassToJson
{
    private static readonly Newtonsoft.Json.JsonSerializerSettings Settings = new Newtonsoft.Json.JsonSerializerSettings
    {
        TypeNameHandling = Newtonsoft.Json.TypeNameHandling.None,
        MaxDepth = 32
    };

    public static System.Type GetDataType(ClassEnum classEnum)
    {
        switch (classEnum)
        {
            case ClassEnum.UdpSceneName: return typeof(UdpSceneName);
            case ClassEnum.UdpGameName: return typeof(UdpGameName);
            case ClassEnum.SettingsData: return typeof(SettingsData);
            case ClassEnum.GameData: return typeof(GameData);
            case ClassEnum.DrawData: return typeof(DrawData);
            case ClassEnum.TimeData: return typeof(TimeData);
            case ClassEnum.OrderData: return typeof(OrderData);
            case ClassEnum.SceneState: return typeof(SceneState);
            case ClassEnum.MsgData: return typeof(MsgData);
            case ClassEnum.HeartbeatData: return typeof(HeartbeatData);
            default: return null;
        }
    }

    public static bool TryGetClassEnum(DataClass data, out ClassEnum classEnum)
    {
        classEnum = default(ClassEnum);
        return data != null && !string.IsNullOrWhiteSpace(data.className) &&
               System.Enum.TryParse(data.className, false, out classEnum) &&
               GetDataType(classEnum) != null && classEnum.ToString() == data.className;
    }

    public static T Parse<T>(string json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json) || !json.TrimStart().StartsWith("{")) return null;
        return Newtonsoft.Json.JsonConvert.DeserializeObject<T>(json, Settings);
    }

    public static bool TryParseEnvelope(string json, out DataClass data)
    {
        data = null;
        try
        {
            DataClass parsed = Parse<DataClass>(json);
            ClassEnum classEnum;
            if (!TryGetClassEnum(parsed, out classEnum) || string.IsNullOrWhiteSpace(parsed.classJson)) return false;
            data = parsed;
            return true;
        }
        catch (System.Exception) { return false; }
    }

    public static DataClass CreateData(ClassEnum classEnum, object data)
    {
        System.Type expectedType = GetDataType(classEnum);
        if (data == null || expectedType == null || !expectedType.IsInstanceOfType(data)) return null;
        try
        {
            return new DataClass(classEnum.ToString(), Newtonsoft.Json.JsonConvert.SerializeObject(data, Settings));
        }
        catch (System.Exception exception)
        {
            Debug.LogError("CreateData 序列化失败：" + exception.Message);
            return null;
        }
    }

    public static string GetJson(DataClass data)
    {
        ClassEnum classEnum;
        if (!TryGetClassEnum(data, out classEnum) || string.IsNullOrWhiteSpace(data.classJson)) return string.Empty;
        return Newtonsoft.Json.JsonConvert.SerializeObject(data, Settings);
    }

    public static string GetJson(ClassEnum classEnum, object data)
    {
        return GetJson(CreateData(classEnum, data));
    }
}
