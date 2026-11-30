namespace ASTER.Workstation.App;

/// <summary>
/// Builds one bounded fallback request when a model returns reasoning but no user-facing answer.
/// </summary>
public static class AsterAnswerCompletionGuard
{
    public static bool IsRetryableEmptyResponse(Exception exception) =>
        exception is InvalidOperationException &&
        exception.Message.StartsWith("Ollama вернул пустой ответ", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<(string Role, string Content)> BuildRetryHistory(
        IReadOnlyList<(string Role, string Content)> history)
    {
        var retry = history.ToList();
        const string instruction =
            "Предыдущая генерация не содержала итогового ответа. Сформируй завершённый ответ пользователю сейчас. " +
            "Не выводи внутренние рассуждения. Не повторяй анализ задачи. Если задача требует кода, верни законченный код и краткое пояснение. " +
            "Если данных недостаточно, прямо укажи, чего не хватает. Ответ должен содержать полезный итоговый текст.";
        var insertAt = retry.Count > 0 &&
            string.Equals(retry[0].Role, "system", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        retry.Insert(insertAt, ("system", instruction));
        return retry;
    }
}
