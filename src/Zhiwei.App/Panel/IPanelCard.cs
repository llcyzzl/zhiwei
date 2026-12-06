namespace Zhiwei.App.Panel;

/// <summary>
/// 面板内容卡片的统一契约：三种模式各一张卡，由 <see cref="ResultPanelWindow"/> 按模式切换。
/// 卡片自行管理取消令牌与错误展示，<see cref="LoadAsync"/> 不会向调用方抛异常（取消除外，会静默）。
/// </summary>
public interface IPanelCard
{
    /// <summary>加载指定原文（同一实例重复调用表示重新加载）。</summary>
    Task LoadAsync(string text);

    /// <summary>停止挂起的请求（窗口关闭 / 切换模式时调用）。</summary>
    void Stop();

    /// <summary>当前卡片可复制的正文；没有可复制内容时为 null。</summary>
    string? CopyText { get; }

    /// <summary>把键盘焦点放到内容区。</summary>
    void FocusContent();
}
