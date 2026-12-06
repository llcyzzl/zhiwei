namespace Zhiwei.Core.Recognition;

/// <summary>
/// 富结果识别入口：把选区文本归一化、识别链接/路径并规划动作候选。
/// 与 Contracts 中的 <c>IRecognizer</c> 互补：该接口返回完整
/// <see cref="RecognitionResult"/>（含匹配详情与诊断码），
/// <c>IRecognizer</c> 只返回动作列表，便于 UI 直接消费。
/// </summary>
public interface IRecognitionEngine
{
    /// <summary>识别一段选区文本。</summary>
    /// <param name="text">选区文本，可为 null。</param>
    /// <returns>识别结果；不抛异常，null/空白返回空结果。</returns>
    RecognitionResult Recognize(string? text);
}
