namespace ASTER.Workstation.App;

public enum AsterActionStatus
{
    ResponseReceived,
    Failed,
    Unverified,
    NotExecuted
}

/// <summary>
/// Evidence-based status for external actions. A successful protocol response is
/// deliberately not treated as proof that the requested real-world change occurred.
/// </summary>
public static class AsterActionVerification
{
    public static AsterActionStatus Classify(bool isError, bool hasPayload)
    {
        if (isError) return AsterActionStatus.Failed;
        return hasPayload ? AsterActionStatus.ResponseReceived : AsterActionStatus.Unverified;
    }

    public static string FormatForModel(AsterActionStatus status, string details)
    {
        var marker = status switch
        {
            AsterActionStatus.ResponseReceived => "RESPONSE_RECEIVED",
            AsterActionStatus.Failed => "FAILED",
            AsterActionStatus.NotExecuted => "NOT_EXECUTED",
            _ => "UNVERIFIED"
        };
        var instruction = status switch
        {
            AsterActionStatus.ResponseReceived =>
                "Инструмент вернул ответ без признака протокольной ошибки. Это само по себе не доказывает, что требуемое действие завершилось успешно; опирайся только на конкретные данные ниже.",
            AsterActionStatus.Failed =>
                "Инструмент сообщил об ошибке. Действие нельзя считать выполненным.",
            AsterActionStatus.NotExecuted =>
                "Действие не выполнялось. Не сообщай об успехе.",
            _ =>
                "Достоверного результата нет. Не сообщай об успехе."
        };

        return $"[ASTER_TOOL_STATUS: {marker}] {instruction}{Environment.NewLine}Результат инструмента:{Environment.NewLine}{details}";
    }
}
