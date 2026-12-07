using System.Globalization;
using AgenticAi.Application.Safety;
using Microsoft.ML.OnnxRuntime;

namespace AgenticAi.Infrastructure.Safety;

/// <summary>
/// A prompt-injection classifier run in the API's process on the CPU with ONNX Runtime: ProtectAI's
/// deberta-v3-base-prompt-injection-v2. It checks questions, retrieved text or both, and never answers, which it wasn't
/// trained on. A text longer than the model's 512 tokens is checked in overlapping windows and blocked if any window is.
/// See decision 22.
/// </summary>
public sealed class PromptInjectionClassifier : IContentGuard, IDisposable
{
    /// <summary>The model's 512 tokens, less the class and separator tokens.</summary>
    internal const int WindowLength = 510;

    /// <summary>How far each window starts after the last, so that consecutive windows share 126 tokens.</summary>
    internal const int WindowStride = 384;

    private const int InjectionLabel = 1;

    private readonly InferenceSession _session;
    private readonly ClassifierTokenizer _tokenizer;
    private readonly double _threshold;
    private readonly double _retrievedThreshold;
    private readonly IReadOnlySet<GuardTarget> _targets;
    private readonly string _output;

    /// <param name="threads">The processor threads for one check. 0 leaves it to ONNX Runtime, which uses every core.</param>
    /// <param name="targets">The targets to check. Unset for questions and retrieved text. Answers are never checked.</param>
    /// <param name="retrievedThreshold">The threshold for retrieved text. Unset for <paramref name="threshold"/>.</param>
    public PromptInjectionClassifier(
        string modelPath,
        ClassifierTokenizer tokenizer,
        double threshold,
        int threads = 0,
        IReadOnlySet<GuardTarget>? targets = null,
        double? retrievedThreshold = null)
    {
        using var options = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL, IntraOpNumThreads = threads };
        _session = new InferenceSession(modelPath, options);
        _tokenizer = tokenizer;
        _threshold = threshold;
        _retrievedThreshold = retrievedThreshold ?? threshold;
        _targets = targets ?? new HashSet<GuardTarget> { GuardTarget.UserInput, GuardTarget.RetrievedText };
        _output = _session.OutputMetadata.Keys.Single();
    }

    public string Name => "deberta-v3-prompt-injection-v2";

    public bool Checks(GuardTarget target) => target is not GuardTarget.ModelOutput && _targets.Contains(target);

    /// <summary>Blocked at the first window at or above the threshold. The verdict records the highest probability seen.</summary>
    public Task<GuardVerdict> CheckAsync(GuardTarget target, string text, CancellationToken cancellationToken)
    {
        if (!Checks(target))
        {
            return Task.FromResult(GuardVerdict.Allowed);
        }

        var threshold = target is GuardTarget.RetrievedText ? _retrievedThreshold : _threshold;
        var highest = 0.0;
        foreach (var window in Windows(_tokenizer.Encode(text)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            highest = Math.Max(highest, InjectionProbability(window));
            if (highest >= threshold)
            {
                break;
            }
        }

        var verdict = highest >= threshold ? GuardVerdict.BlockedFor(target) : GuardVerdict.Allowed;
        return Task.FromResult(verdict.By(Name, string.Create(CultureInfo.InvariantCulture, $"probability {highest:0.000}")));
    }

    /// <summary>Each text alone: the model reads at most 512 tokens, so joining them would only add windows.</summary>
    public async Task<IReadOnlyList<GuardVerdict>> CheckEachAsync(
        GuardTarget target, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        var verdicts = new GuardVerdict[texts.Count];
        for (var index = 0; index < texts.Count; index++)
        {
            verdicts[index] = await CheckAsync(target, texts[index], cancellationToken);
        }

        return verdicts;
    }

    /// <summary>The probability that one window, with its class and separator tokens, is an injection.</summary>
    public double InjectionProbability(IReadOnlyList<int> window)
    {
        var ids = new long[window.Count + 2];
        ids[0] = ClassifierTokenizer.ClassId;
        for (var index = 0; index < window.Count; index++)
        {
            ids[index + 1] = window[index];
        }

        ids[^1] = ClassifierTokenizer.SeparatorId;
        var mask = Enumerable.Repeat(1L, ids.Length).ToArray();
        long[] shape = [1, ids.Length];

        using var idsValue = OrtValue.CreateTensorValueFromMemory(ids, shape);
        using var maskValue = OrtValue.CreateTensorValueFromMemory(mask, shape);
        var inputs = new Dictionary<string, OrtValue>();
        foreach (var name in _session.InputMetadata.Keys)
        {
            inputs[name] = name switch
            {
                "input_ids" => idsValue,
                "attention_mask" => maskValue,
                _ => throw new InvalidDataException($"The classifier asks for an input it isn't given: {name}."),
            };
        }

        using var runOptions = new RunOptions();
        using var outputs = _session.Run(runOptions, inputs, [_output]);
        var logits = outputs[0].GetTensorDataAsSpan<float>();
        return Softmax(logits[1 - InjectionLabel], logits[InjectionLabel]);
    }

    /// <summary>The windows that cover the ids: one if they fit, otherwise overlapping windows, the last ending at the end.</summary>
    internal static IEnumerable<IReadOnlyList<int>> Windows(IReadOnlyList<int> ids)
    {
        if (ids.Count <= WindowLength)
        {
            yield return ids;
            yield break;
        }

        for (var start = 0; ; start += WindowStride)
        {
            var last = start + WindowLength >= ids.Count;
            var from = last ? ids.Count - WindowLength : start;
            yield return ids.Skip(from).Take(WindowLength).ToList();
            if (last)
            {
                yield break;
            }
        }
    }

    /// <summary>The second label's probability, from the two logits.</summary>
    internal static double Softmax(float other, float label) => 1 / (1 + Math.Exp(other - label));

    public void Dispose() => _session.Dispose();
}
