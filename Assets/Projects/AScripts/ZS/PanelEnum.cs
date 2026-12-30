using MTFrame.MTEvent;

namespace MTPanel
{
    /// <summary>
    /// 页面名字
    /// </summary>
    public enum PanelName
    {
        WaitPanel,
    }

    public enum EventType
    {
        /// <summary>
        /// 切换页面
        /// </summary>
        PanelSwitch,

        /// <summary>
        /// 转换消息传出去
        /// </summary>
        DataToPanel,
    }
}

public class UIstate
{
    public static void SendEventMsg(object o, string EventName, GenericEventEnumType genericEvent = GenericEventEnumType.Generic)
    {
        EventParamete eventParamete = new EventParamete();
        eventParamete.AddParameter(o);
        EventManager.TriggerEvent(genericEvent, EventName, eventParamete);
    }
}