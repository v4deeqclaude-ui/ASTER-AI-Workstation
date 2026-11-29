using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterTaskPlannerTests
{

    [Fact]
    public void ActionVerification_DistinguishesResponseFromConfirmedSuccess()
    {
        Assert.Equal(AsterActionStatus.ResponseReceived,
            AsterActionVerification.Classify(isError: false, hasPayload: true));
        Assert.Contains("не доказывает", AsterActionVerification.FormatForModel(
            AsterActionStatus.ResponseReceived, "Команда принята"));
    }

    [Fact]
    public void ActionVerification_RejectsExplicitToolErrors()
    {
        Assert.Equal(AsterActionStatus.Failed,
            AsterActionVerification.Classify(isError: true, hasPayload: true));
        Assert.Contains("FAILED", AsterActionVerification.FormatForModel(
            AsterActionStatus.Failed, "ошибка сервера"));
    }

    [Fact]
    public void ActionVerification_MarksEmptyToolResultAsUnverified()
    {
        Assert.Equal(AsterActionStatus.Unverified,
            AsterActionVerification.Classify(isError: false, hasPayload: false));
    }

    [Fact]
    public void ActionVerification_DoesNotTreatUnexecutedActionAsSuccess()
    {
        Assert.Contains("NOT_EXECUTED", AsterActionVerification.FormatForModel(
            AsterActionStatus.NotExecuted, "Пользователь отклонил действие"));
    }

    [Fact]
    public void ResponseQualityGuard_FindsContradictoryCompletionClaims()
    {
        var findings = AsterResponseQualityGuard.Analyze("Задача выполнено, но не удалось выполнить проверку.");
        Assert.Contains(findings, x => x.Contains("противоречие", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ResponseQualityGuard_DoesNotMistakeOneNegativeStatementForContradiction()
    {
        Assert.Empty(AsterResponseQualityGuard.Analyze("Задача не выполнена."));
        Assert.Empty(AsterResponseQualityGuard.Analyze("Сервис недоступен и не работает."));
    }

    [Fact]
    public void ResponseQualityGuard_FindsUnsubstantiatedCertainty()
    {
        var findings = AsterResponseQualityGuard.Analyze("Гарантирую, что всё исправлено.");
        Assert.Contains(findings, x => x.Contains("Категоричное", StringComparison.Ordinal));
    }

    [Fact]
    public void ResponseQualityGuard_DoesNotFlagNeutralInformationalAnswer()
    {
        Assert.Empty(AsterResponseQualityGuard.Analyze("Чтобы открыть настройки, нажми кнопку с шестерёнкой."));
    }

    [Fact]
    public void ResponseQualityGuard_HandlesEmptyAnswer()
    {
        Assert.NotEmpty(AsterResponseQualityGuard.Analyze(" "));
    }

    [Fact]
    public void ResponseQualityGuard_ProvidesSelfReviewChecklist()
    {
        var guidance = AsterResponseQualityGuard.BuildSelfReviewGuidance();
        Assert.Contains("противоречат", guidance);
        Assert.Contains("реальными результатами инструментов", guidance);
    }

    [Fact]
    public void ShortContinueMessage_InheritsPreviousMultiStepTask()
    {
        var guidance = AsterTaskPlanner.BuildGuidance(
            "CHAT",
            "давай",
            "Создай проект, затем подключи интеграцию и проверь результат по шагам.");

        Assert.Contains("МНОГОЭТАПНАЯ ЗАДАЧА", guidance);
        Assert.Contains("КОНТЕКСТ ПРОДОЛЖЕНИЯ", guidance);
    }

    [Fact]
    public void ShortContinueMessage_InheritsPreviousAction()
    {
        var guidance = AsterTaskPlanner.BuildGuidance(
            "CHAT",
            "продолжай",
            "Добавь новый инструмент в музыкальный проект.");

        Assert.Contains("ПРАКТИЧЕСКОЕ ДЕЙСТВИЕ", guidance);
        Assert.Contains("КОНТЕКСТ ПРОДОЛЖЕНИЯ", guidance);
    }

    [Fact]
    public void SimpleQuestion_DoesNotBecomeAction()
    {
        var guidance = AsterTaskPlanner.BuildGuidance(
            "CHAT",
            "Почему небо голубое?");

        Assert.Contains("ПРЯМОЙ ОТВЕТ", guidance);
        Assert.DoesNotContain("ПРАКТИЧЕСКОЕ ДЕЙСТВИЕ", guidance);
    }

    [Fact]
    public void ExplicitMultiStepRequest_IsPlanned()
    {
        var guidance = AsterTaskPlanner.BuildGuidance(
            "CHAT",
            "Сначала проверь проект, затем исправь ошибки и после этого собери приложение.");

        Assert.Contains("МНОГОЭТАПНАЯ ЗАДАЧА", guidance);
    }

    [Fact]
    public void IntentAnalyzer_DetectsTroubleshootingAndComparison()
    {
        Assert.Equal(AsterIntentKind.Troubleshoot, AsterIntentAnalyzer.Analyze("FL Studio не отвечает, помоги найти ошибку").Kind);
        Assert.Equal(AsterIntentKind.Compare, AsterIntentAnalyzer.Analyze("Сравни два варианта и скажи, что лучше").Kind);
    }

    [Fact]
    public void Planner_TreatsComparisonAsAnActionableRequest()
    {
        var guidance = AsterTaskPlanner.BuildGuidance(
            "CHAT",
            "Сравни локальную Qwen и облачную модель по скорости и качеству.");

        Assert.Contains("ПРАКТИЧЕСКОЕ ДЕЙСТВИЕ", guidance);
    }

    [Fact]
    public void IntentAnalyzer_PreservesPriorIntentForShortFollowUp()
    {
        var result = AsterIntentAnalyzer.Analyze("давай", "Исправь ошибку запуска приложения.");
        Assert.Equal(AsterIntentKind.Troubleshoot, result.Kind);
        Assert.True(result.IsFollowUp);
    }

    [Fact]
    public void IntentAnalyzer_DoesNotTreatLongMessageAsFollowUp()
    {
        Assert.False(AsterIntentAnalyzer.IsShortFollowUp("давай создадим совершенно новый проект"));
    }

    [Fact]
    public void MemoryCapture_StoresExplicitPreference()
    {
        var accepted = AsterMemoryService.TryBuildMemoryCandidate(
            "Я предпочитаю работать с локальной моделью без облачных сервисов.",
            out var category, out var fact, out var confidence);

        Assert.True(accepted);
        Assert.Equal("Предпочтения", category);
        Assert.Contains("локальной моделью", fact);
        Assert.Equal(0.82, confidence);
    }

    [Fact]
    public void MemoryCapture_RejectsSensitiveAndQuestionMessages()
    {
        Assert.False(AsterMemoryService.TryBuildMemoryCandidate(
            "Запомни мой пароль от аккаунта: example123", out _, out _, out _));
        Assert.False(AsterMemoryService.TryBuildMemoryCandidate(
            "Я предпочитаю локальную модель?", out _, out _, out _));
    }

    [Fact]
    public void MemoryCapture_RecognizesCurrentProjectContext()
    {
        var accepted = AsterMemoryService.TryBuildMemoryCandidate(
            "Сейчас работаю над проектом ASTER AI Workstation.",
            out var category, out _, out _);

        Assert.True(accepted);
        Assert.Equal("Проекты", category);
    }

    [Fact]
    public void MemoryRanking_PrioritizesRelatedMusicContext()
    {
        var now = DateTime.UtcNow;
        var memories = new[]
        {
            new AsterMemoryEntry
            {
                Id = 1, Category = "Музыка", Fact = "Работаю с FL Studio и создаю MIDI-партии",
                SourceWorkspace = "MUSIC", Confidence = 0.9, CreatedUtc = now,
                UpdatedUtc = now, UseCount = 2
            },
            new AsterMemoryEntry
            {
                Id = 2, Category = "Проекты", Fact = "Разрабатываю сцену Unity для игры",
                SourceWorkspace = "GAME", Confidence = 0.9, CreatedUtc = now,
                UpdatedUtc = now, UseCount = 10
            }
        };

        var ranked = AsterMemoryService.RankMemories(memories, "FL Studio MIDI", 6, "MUSIC", now);

        Assert.Single(ranked);
        Assert.Equal(1, ranked[0].Id);
    }

    [Fact]
    public void MemoryRanking_DoesNotMatchOnlyPartialShortSubstrings()
    {
        var now = DateTime.UtcNow;
        var memories = new[]
        {
            new AsterMemoryEntry
            {
                Id = 1, Category = "Технологии", Fact = "Кодировка интерфейса UTF-8",
                SourceWorkspace = "CHAT", Confidence = 0.9, CreatedUtc = now,
                UpdatedUtc = now
            }
        };

        var ranked = AsterMemoryService.RankMemories(memories, "код", 6, "CHAT", now);

        Assert.Empty(ranked);
    }

    [Fact]
    public void MemoryRanking_UsesRepeatedlyHelpfulMemoriesAsTieBreaker()
    {
        var now = DateTime.UtcNow;
        var memories = new[]
        {
            new AsterMemoryEntry
            {
                Id = 1, Category = "Проекты", Fact = "Мой проект ASTER",
                SourceWorkspace = "CHAT", Confidence = 0.8, CreatedUtc = now,
                UpdatedUtc = now, UseCount = 20, LastUsedUtc = now
            },
            new AsterMemoryEntry
            {
                Id = 2, Category = "Проекты", Fact = "Мой проект ASTER",
                SourceWorkspace = "CHAT", Confidence = 0.8, CreatedUtc = now,
                UpdatedUtc = now, UseCount = 0
            }
        };

        var ranked = AsterMemoryService.RankMemories(memories, "проект ASTER", 6, "CHAT", now);

        Assert.Equal(new long[] { 1, 2 }, ranked.Select(x => x.Id));
    }

    [Fact]
    public void SemanticMemoryRanking_FindsMeaningWithoutSharedKeywords()
    {
        var now = DateTime.UtcNow;
        var memories = new[]
        {
            new AsterMemoryEntry
            {
                Id = 7, Category = "Инструменты", Fact = "Работаю с FL Studio и создаю MIDI-партии",
                SourceWorkspace = "MUSIC", Confidence = 0.9, CreatedUtc = now,
                UpdatedUtc = now, EmbeddingModel = "nomic-embed-text",
                EmbeddingJson = System.Text.Json.JsonSerializer.Serialize(new[] { 0.98f, 0.20f, 0.05f })
            }
        };

        var ranked = AsterMemoryService.RankMemories(
            memories, "какая у меня любимая среда?", 6, "CHAT", now,
            new[] { 1.0f, 0.18f, 0.02f }, "nomic-embed-text");

        Assert.Single(ranked);
        Assert.Equal(7, ranked[0].Id);
    }

    [Fact]
    public void SemanticMemoryRanking_IgnoresVectorsFromDifferentModels()
    {
        var now = DateTime.UtcNow;
        var memories = new[]
        {
            new AsterMemoryEntry
            {
                Id = 8, Category = "Инструменты", Fact = "Работаю с FL Studio и MIDI",
                SourceWorkspace = "MUSIC", Confidence = 0.9, CreatedUtc = now,
                UpdatedUtc = now, EmbeddingModel = "another-model",
                EmbeddingJson = System.Text.Json.JsonSerializer.Serialize(new[] { 1.0f, 0.0f })
            }
        };

        var ranked = AsterMemoryService.RankMemories(
            memories, "какая у меня любимая среда?", 6, "CHAT", now,
            new[] { 1.0f, 0.0f }, "nomic-embed-text");

        Assert.Empty(ranked);
    }

    [Fact]
    public void SemanticMemory_CosineSimilarityHandlesDimensionsAndZeroVectors()
    {
        Assert.Equal(1.0, AsterMemoryService.CosineSimilarity(
            new[] { 1.0f, 0.0f }, new[] { 2.0f, 0.0f }), 5);
        Assert.Equal(0.0, AsterMemoryService.CosineSimilarity(
            new[] { 1.0f, 0.0f }, new[] { 1.0f }), 5);
        Assert.Equal(0.0, AsterMemoryService.CosineSimilarity(
            new[] { 0.0f, 0.0f }, new[] { 1.0f, 0.0f }), 5);
    }

    [Fact]
    public void FollowUpWithoutPriorContext_RemainsDirect()
    {
        var guidance = AsterTaskPlanner.BuildGuidance("CHAT", "давай");

        Assert.Contains("ПРЯМОЙ ОТВЕТ", guidance);
        Assert.DoesNotContain("КОНТЕКСТ ПРОДОЛЖЕНИЯ", guidance);
    }

    [Fact]
    public void MemoryCurator_AcceptsOnlyFactsBackedByExactUserEvidence()
    {
        var source = "Я предпочитаю работать только с локальными моделями на своём компьютере.";
        var response = """
            {"facts":[
              {"category":"Предпочтения","fact":"Я предпочитаю локальные модели на своём компьютере","evidence":"работать только с локальными моделями на своём компьютере","confidence":0.91,"replaces_id":null},
              {"category":"Проекты","fact":"Пользователь разрабатывает ASTER","evidence":"Пользователь разрабатывает ASTER","confidence":0.99,"replaces_id":null}
            ]}
            """;

        var parsed = AsterMemoryCurator.ParseCandidates(response, source, Array.Empty<AsterMemoryEntry>());

        Assert.Single(parsed);
        Assert.Equal("Предпочтения", parsed[0].Category);
    }

    [Fact]
    public void MemoryCurator_RejectsSensitiveContentAndUnverifiedEvidence()
    {
        var source = "Мой пароль от аккаунта: very-secret-password";
        var response = """
            {"facts":[{"category":"Важное","fact":"Пароль пользователя","evidence":"very-secret-password","confidence":0.99,"replaces_id":null}]}
            """;

        Assert.Empty(AsterMemoryCurator.ParseCandidates(response, source, Array.Empty<AsterMemoryEntry>()));

        var safeSource = "Я предпочитаю локальные модели для работы.";
        var inventedEvidence = """
            {"facts":[{"category":"Предпочтения","fact":"Люблю облачные модели","evidence":"я обожаю облачные модели","confidence":0.99,"replaces_id":null}]}
            """;
        Assert.Empty(AsterMemoryCurator.ParseCandidates(inventedEvidence, safeSource, Array.Empty<AsterMemoryEntry>()));
    }

    [Fact]
    public void MemoryCurator_OnlyAllowsReplacementOfKnownActiveFactInSameCategory()
    {
        var existing = new[]
        {
            new AsterMemoryEntry { Id = 42, Category = "Предпочтения", Fact = "Предпочитаю облачные модели", Status = "active" },
            new AsterMemoryEntry { Id = 43, Category = "Проекты", Fact = "Старый проект", Status = "active" }
        };
        var source = "Теперь я предпочитаю только локальные модели.";
        var response = """
            {"facts":[
              {"category":"Предпочтения","fact":"Теперь предпочитаю только локальные модели","evidence":"я предпочитаю только локальные модели","confidence":0.9,"replaces_id":42},
              {"category":"Предпочтения","fact":"Новая запись","evidence":"я предпочитаю только локальные модели","confidence":0.9,"replaces_id":43}
            ]}
            """;

        var parsed = AsterMemoryCurator.ParseCandidates(response, source, existing);

        Assert.Equal(2, parsed.Count);
        Assert.Equal(42, parsed[0].ReplacesId);
        Assert.Null(parsed[1].ReplacesId);
    }

    [Fact]
    public void MemoryCuration_MergesOnlyVerySimilarFactsInSameCategoryAndModel()
    {
        var memories = new[]
        {
            new AsterMemoryEntry
            {
                Id = 10, Category = "Предпочтения", Fact = "Предпочитаю локальную модель",
                Status = "active", EmbeddingModel = "nomic-embed-text",
                EmbeddingJson = "[1,0]"
            },
            new AsterMemoryEntry
            {
                Id = 11, Category = "Проекты", Fact = "Работаю над проектом",
                Status = "active", EmbeddingModel = "nomic-embed-text",
                EmbeddingJson = "[1,0]"
            },
            new AsterMemoryEntry
            {
                Id = 12, Category = "Предпочтения", Fact = "Старый вектор из другой модели",
                Status = "active", EmbeddingModel = "other-model",
                EmbeddingJson = "[1,0]"
            },
            new AsterMemoryEntry
            {
                Id = 13, Category = "Предпочтения", Fact = "Устаревшая запись",
                Status = "superseded", EmbeddingModel = "nomic-embed-text",
                EmbeddingJson = "[1,0]"
            }
        };

        var match = AsterMemoryService.FindSemanticDuplicateId(
            memories, "Предпочтения", new float[] { 1, 0 }, "nomic-embed-text");

        Assert.Equal(10, match);
    }

    [Fact]
    public void MemoryCuration_DoesNotMergeWeakOrCrossCategoryMatches()
    {
        var memories = new[]
        {
            new AsterMemoryEntry
            {
                Id = 20, Category = "Проекты", Fact = "Проект",
                Status = "active", EmbeddingModel = "nomic-embed-text",
                EmbeddingJson = "[1,0]"
            }
        };

        Assert.Null(AsterMemoryService.FindSemanticDuplicateId(
            memories, "Предпочтения", new float[] { 0, 1 }, "nomic-embed-text"));
    }


    [Fact]
    public void AdaptiveLearning_CapturesExplicitDurableCorrection()
    {
        const string message = "Впредь не присылай мне короткие промежуточные отчёты, присылай один итоговый отчёт.";
        var candidate = AsterAdaptiveLearningService.TryBuildCandidate(message);

        Assert.NotNull(candidate);
        Assert.Contains("не присылай", candidate!.Rule, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(message, candidate.Evidence);
    }

    [Fact]
    public void AdaptiveLearning_CapturesRepeatedBehaviorRequestWithoutAdjacentSentences()
    {
        const string message = "Я работаю над проектом. Не присылай мне каждый раз маленькие отчёты, присылай один итоговый.";
        var candidate = AsterAdaptiveLearningService.TryBuildCandidate(message);

        Assert.NotNull(candidate);
        Assert.Contains("Не присылай мне каждый раз", candidate!.Rule, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Я работаю над проектом", candidate.Rule, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AdaptiveLearning_CapturesExplicitPreference()
    {
        var candidate = AsterAdaptiveLearningService.TryBuildCandidate(
            "Я предпочитаю получать технические инструкции по шагам.");

        Assert.NotNull(candidate);
        Assert.Contains("Устойчивое предпочтение", candidate!.Rule);
        Assert.Contains("инструкции по шагам", candidate.Rule);
    }

    [Fact]
    public void AdaptiveLearning_IgnoresOneOffRequests()
    {
        Assert.Null(AsterAdaptiveLearningService.TryBuildCandidate("Сделай этот отчёт короче, пожалуйста."));
        Assert.Null(AsterAdaptiveLearningService.TryBuildCandidate("Добавь инструмент в текущий проект."));
    }

    [Fact]
    public void AdaptiveLearning_RejectsQuestionsAndSensitiveInformation()
    {
        Assert.Null(AsterAdaptiveLearningService.TryBuildCandidate("Я предпочитаю локальную модель?"));
        Assert.Null(AsterAdaptiveLearningService.TryBuildCandidate("Запомни мой пароль: example-secret-password"));
        Assert.Null(AsterAdaptiveLearningService.TryBuildCandidate("Впредь учитывай мой медицинский диагноз при ответах."));
    }

    [Fact]
    public void AdaptiveLearning_RejectsVagueRulesAndShortMessages()
    {
        Assert.Null(AsterAdaptiveLearningService.TryBuildCandidate("Впредь делай так."));
        Assert.Null(AsterAdaptiveLearningService.TryBuildCandidate("Всегда так."));
        Assert.Null(AsterAdaptiveLearningService.TryBuildCandidate("Запомни"));
    }

    [Fact]
    public void AdaptiveLearning_PromptSeparatesRulesFromReferenceMemories()
    {
        var now = DateTime.UtcNow;
        var prompt = AsterIntelligenceService.BuildSystemPrompt(
            "CHAT",
            "ИИ-чат",
            null,
            new[]
            {
                new AsterMemoryEntry
                {
                    Id = 1, Category = "Адаптивные правила",
                    Fact = "Постоянное правило пользователя: не присылать промежуточные отчёты.",
                    Status = "active", UpdatedUtc = now
                },
                new AsterMemoryEntry
                {
                    Id = 2, Category = "Проекты",
                    Fact = "Пользователь работает над ASTER.",
                    Status = "active", UpdatedUtc = now
                }
            },
            "Продолжай работу.");

        Assert.Contains("АДАПТИВНЫЕ ПРАВИЛА ПОЛЬЗОВАТЕЛЯ", prompt);
        Assert.Contains("не присылать промежуточные отчёты", prompt);
        Assert.Contains("РЕЛЕВАНТНЫЕ ЛОКАЛЬНЫЕ ВОСПОМИНАНИЯ", prompt);
        Assert.Contains("текущем сообщении", prompt);
    }


    [Fact]
    public void Reasoning_ExtractsExplicitConstraintsAndRequiresApprovalForDestructiveActions()
    {
        var analysis = AsterReasoningService.Analyze(
            "CHAT",
            "Удали старые записи и опубликуй отчёт. Не меняй основную ветку.");

        Assert.True(analysis.RequiresApproval);
        Assert.True(analysis.RequiresVerification);
        Assert.Contains(analysis.Constraints, x => x.Contains("Не меняй основную ветку", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Reasoning_RecognizesMultiStepTasksAndVerification()
    {
        var analysis = AsterReasoningService.Analyze(
            "CHAT",
            "Сначала проверь проект, затем исправь ошибки и собери приложение.");

        Assert.True(analysis.RequiresPlan);
        Assert.True(analysis.RequiresVerification);
    }

    [Fact]
    public void Reasoning_RestoresGoalForShortFollowUp()
    {
        const string prior = "Создай MIDI-партию, сохрани текущие дорожки и проверь результат.";
        var analysis = AsterReasoningService.Analyze("MUSIC", "давай", prior);

        Assert.True(analysis.IsFollowUp);
        Assert.Equal(prior, analysis.Goal);
        Assert.Contains(analysis.Constraints, x => x.Contains("сохрани текущие дорожки", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Reasoning_DoesNotOvercomplicateSimpleExplanations()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "Почему небо голубое?");

        Assert.False(analysis.RequiresPlan);
        Assert.False(analysis.RequiresVerification);
        Assert.False(analysis.RequiresApproval);
        Assert.Empty(analysis.Constraints);
        Assert.Contains("ответь прямо", AsterReasoningService.BuildGuidance("CHAT", "Почему небо голубое?"));
    }

    [Fact]
    public void Reasoning_GuidanceSeparatesFactsAssumptionsAndVerification()
    {
        var guidance = AsterReasoningService.BuildGuidance(
            "CHAT",
            "Сначала проанализируй проект, затем исправь ошибки и проверь сборку.");

        Assert.Contains("подтверждённые факты от предположений", guidance);
        Assert.Contains("критерий готовности", guidance);
        Assert.Contains("наблюдаемый результат", guidance);
    }


    [Fact]
    public void TaskEngine_ExtractsBoundedNumberedPlanFromAssistantResponse()
    {
        const string answer = """
            План:
            1. Изучи текущую архитектуру приложения.
            2. Добавь локальное хранилище задач.
            3. Проверь сборку и автоматические тесты.
            Готово: план подготовлен.
            """;

        var steps = AsterTaskExecutionService.ExtractPlanSteps(answer, "Развивай ASTER.");

        Assert.Equal(3, steps.Count);
        Assert.Contains("Изучи текущую архитектуру", steps[0]);
        Assert.DoesNotContain(steps, x => x.StartsWith("Готово:", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TaskEngine_UsesGoalFallbackWhenResponseHasNoUsablePlan()
    {
        var steps = AsterTaskExecutionService.ExtractPlanSteps(
            "Я могу помочь с этой задачей.",
            "Создай и проверь локальный механизм задач.");

        Assert.Single(steps);
        Assert.Contains("Создай и проверь", steps[0]);
    }

    [Fact]
    public void TaskEngine_OnlyRetriesClearlyReadOnlyTools()
    {
        Assert.True(AsterTaskExecutionService.IsSafeToRetryReadOnlyTool("read_file"));
        Assert.True(AsterTaskExecutionService.IsSafeToRetryReadOnlyTool("list_projects"));
        Assert.True(AsterTaskExecutionService.IsSafeToRetryReadOnlyTool("get_status"));

        Assert.False(AsterTaskExecutionService.IsSafeToRetryReadOnlyTool("create_file"));
        Assert.False(AsterTaskExecutionService.IsSafeToRetryReadOnlyTool("delete_project"));
        Assert.False(AsterTaskExecutionService.IsSafeToRetryReadOnlyTool("get_and_delete_record"));
        Assert.False(AsterTaskExecutionService.IsSafeToRetryReadOnlyTool("execute_command"));
    }

    [Fact]
    public void TaskEngine_ProgressDoesNotClaimUnverifiedCompletion()
    {
        var snapshot = new AsterTaskSnapshot(
            17, "Измени проект и проверь результат.",
            "AwaitingVerification", 3, 2, DateTime.UtcNow);

        var progress = AsterTaskExecutionService.FormatProgress(snapshot);

        Assert.Contains("ожидает проверки фактического результата", progress);
        Assert.DoesNotContain("успешно завершена", progress);
        Assert.Contains("этапов: 3", progress);
        Assert.Contains("действий инструментов: 2", progress);
    }


    [Fact]
    public void TaskEngine_RedactsSensitiveTaskTextBeforePersistence()
    {
        Assert.Equal(
            "[Текст скрыт: возможные чувствительные данные]",
            AsterTaskExecutionService.SanitizeStoredText("Установи API key: sk-example-secret"));

        Assert.Equal(
            "Проверь сборку проекта",
            AsterTaskExecutionService.SanitizeStoredText("Проверь сборку проекта"));
    }


    [Fact]
    public void ResponseQualityGuard_AcceptsOnlyCorrectionWithFewerFindings()
    {
        const string original = "Задача выполнено, но не удалось выполнить проверку.";
        const string corrected = "Проверка не была выполнена, поэтому результат пока не подтверждён.";

        Assert.True(AsterResponseQualityGuard.IsImproved(original, corrected));
        Assert.False(AsterResponseQualityGuard.IsImproved(original, original));
        Assert.False(AsterResponseQualityGuard.IsImproved(original, ""));
    }

    [Fact]
    public void ResponseQualityGuard_CorrectionPromptPreservesEvidenceAndUserConstraints()
    {
        var request = AsterResponseQualityGuard.BuildCorrectionRequest(
            new[] { "Обнаружено противоречие." });

        Assert.Contains("Не добавляй новые факты", request);
        Assert.Contains("Сохраняй исходные ограничения пользователя", request);
        Assert.Contains("не подтверждено результатом инструмента", request);
        Assert.Contains("Верни только исправленный ответ", request);
    }


    [Fact]
    public void FlStudioBridge_ParsesOnlyMatchingSuccessfulCommandAcknowledgement()
    {
        const string json = """{"id":"command-123","ok":true,"message":"Темп установлен и проверен."}""";

        Assert.True(FlStudioConnectorService.TryParseBridgeResult(json, "command-123", out var result));
        Assert.True(result.ResponseReceived);
        Assert.True(result.Succeeded);
        Assert.Equal("Темп установлен и проверен.", result.Message);
    }

    [Fact]
    public void FlStudioBridge_RejectsStaleCommandAcknowledgements()
    {
        const string json = """{"id":"old-command","ok":true,"message":"Старый ответ"}""";

        Assert.False(FlStudioConnectorService.TryParseBridgeResult(json, "new-command", out var result));
        Assert.False(result.ResponseReceived);
    }

    [Fact]
    public void FlStudioBridge_ReportsScriptErrorsWithoutTreatingThemAsSuccess()
    {
        const string json = """{"id":"command-456","ok":false,"message":"Канал не выбран."}""";

        Assert.True(FlStudioConnectorService.TryParseBridgeResult(json, "command-456", out var result));
        Assert.True(result.ResponseReceived);
        Assert.False(result.Succeeded);
        Assert.Equal("Канал не выбран.", result.Message);
    }

    [Fact]
    public void FlStudioBridge_IgnoresMalformedResultJson()
    {
        Assert.False(FlStudioConnectorService.TryParseBridgeResult("{not-json", "command", out var result));
        Assert.False(result.ResponseReceived);
    }
}
