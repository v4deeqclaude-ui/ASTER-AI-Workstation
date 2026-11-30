using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterAnswerCompletionGuardTests
{
    [Fact]
    public void IsRetryableEmptyResponse_RecognizesOnlyEmptyOllamaAnswer()
    {
        Assert.True(AsterAnswerCompletionGuard.IsRetryableEmptyResponse(
            new InvalidOperationException("Ollama вернул пустой ответ. Проверь выбранную модель.")));
        Assert.False(AsterAnswerCompletionGuard.IsRetryableEmptyResponse(
            new InvalidOperationException("Ollama (500): internal error")));
        Assert.False(AsterAnswerCompletionGuard.IsRetryableEmptyResponse(
            new HttpRequestException("Connection refused")));
    }

    [Fact]
    public void BuildRetryHistory_PreservesConversationAndAddsCompletionInstruction()
    {
        var history = new List<(string Role, string Content)>
        {
            ("system", "Основные правила ASTER."),
            ("user", "Напиши законченный пример C#.")
        };

        var retry = AsterAnswerCompletionGuard.BuildRetryHistory(history);

        Assert.Equal(history.Count + 1, retry.Count);
        Assert.Equal(history[0], retry[0]);
        Assert.Equal("system", retry[1].Role);
        Assert.Contains("завершённый ответ", retry[1].Content);
        Assert.Equal(history[1], retry[2]);
    }
}
