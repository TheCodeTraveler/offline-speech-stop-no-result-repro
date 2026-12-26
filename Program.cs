using System.Diagnostics;
using System.Globalization;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using CommunityToolkit.Maui.Core;
using CommunityToolkit.Maui.Media;

var isControl = args.Contains("--silence");
var usesEngineDirectly = args.Contains("--engine");
var collectsGarbage = args.Contains("--last-word-gc");
var stopsAfterLastWord = collectsGarbage || args.Contains("--last-word");
var speaksItself = args.Contains("--speak");

// Like an app, everything runs on one thread with a SynchronizationContext, where System.Speech raises its events
return UiThread.Run(usesEngineDirectly ? RunEngine : RunToolkit);

async Task<int> RunToolkit()
{
    var speechToText = OfflineSpeechToText.Default;
    // Static methods: the toolkit's events hold their handlers weakly, so a lambda could be collected before the event is raised
    speechToText.RecognitionResultUpdated += Listener.OnUpdated;
    speechToText.RecognitionResultCompleted += Listener.OnCompleted;
    speechToText.StateChanged += Listener.OnStateChanged;

    var culture = CultureInfo.GetCultureInfo("en-US");
    var options = isControl
        ? new SpeechToTextOptions { Culture = culture, ShouldReportPartialResults = true, AutoStopSilenceTimeout = TimeSpan.FromSeconds(10) }
        : new SpeechToTextOptions { Culture = culture, ShouldReportPartialResults = true };

    await speechToText.StartListenAsync(options);
    Console.WriteLine("StartListenAsync: listening");
    await Say("Hello world. This is a test.");

    // --last-word: like a push-to-talk button, the app stops before the recognizer has reported anything
    if (!stopsAfterLastWord && await Task.WhenAny(Listener.Heard.Task, Task.Delay(TimeSpan.FromSeconds(30))) != Listener.Heard.Task)
    {
        Console.WriteLine("INCONCLUSIVE: the recognizer heard nothing in 30 seconds");
        return 2;
    }

    if (isControl)
    {
        Console.WriteLine("Waiting for AutoStopSilenceTimeout (10 seconds of silence)");
    }
    else
    {
        Console.WriteLine($"Calling StopListenAsync, state {speechToText.CurrentState}");
        await speechToText.StopListenAsync();
        if (collectsGarbage)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Console.WriteLine($"StopListenAsync returned, state {speechToText.CurrentState}");
    }

    await Task.WhenAny(Listener.Completed.Task, Task.Delay(TimeSpan.FromSeconds(20)));
    Console.WriteLine($"RecognitionResultCompleted raised: {Listener.CompletedCount} times");
    Console.WriteLine(Listener.CompletedCount == 1
        ? "OK: the app got the final result"
        : "BUG: the app never gets the final result");
    return Listener.CompletedCount == 1 ? 0 : 1;
}

// The same steps with System.Speech alone, but the handler stays and the engine is disposed only after RecognizeCompleted
async Task<int> RunEngine()
{
    var completed = new TaskCompletionSource<RecognizeCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
    using var engine = new SpeechRecognitionEngine(CultureInfo.GetCultureInfo("en-US"));
    engine.LoadGrammarAsync(new DictationGrammar());
    engine.SpeechRecognized += (_, e) => { Console.WriteLine($"SpeechRecognized: \"{e.Result.Text}\""); Listener.Heard.TrySetResult(); };
    engine.RecognizeCompleted += (_, e) => completed.TrySetResult(e);
    engine.SetInputToDefaultAudioDevice();
    engine.RecognizeAsync(RecognizeMode.Multiple);
    await Say("Hello world. This is a test.");
    await Task.WhenAny(Listener.Heard.Task, Task.Delay(TimeSpan.FromSeconds(30)));

    Console.WriteLine($"Calling RecognizeAsyncStop, audio state {engine.AudioState}");
    var clock = Stopwatch.StartNew();
    engine.RecognizeAsyncStop();
    if (await Task.WhenAny(completed.Task, Task.Delay(TimeSpan.FromSeconds(20))) != completed.Task)
    {
        Console.WriteLine("RecognizeCompleted was not raised");
        return 1;
    }

    var result = await completed.Task;
    Console.WriteLine($"RecognizeCompleted raised after {clock.ElapsedMilliseconds} ms: Cancelled={result.Cancelled}, Error={result.Error?.Message ?? "none"}");
    return 0;
}

async Task Say(string text)
{
    if (!speaksItself)
    {
        Console.WriteLine($"Say: \"{text}\"" + (stopsAfterLastWord ? " Then press Enter at once." : ""));
        if (stopsAfterLastWord)
        {
            await Task.Run(Console.ReadLine);
        }

        return;
    }

    await Task.Delay(TimeSpan.FromSeconds(2));
    using var synthesizer = new SpeechSynthesizer();
    synthesizer.SetOutputToDefaultAudioDevice();
    await Task.Run(() => synthesizer.Speak(text));
}

static class Listener
{
    public static readonly TaskCompletionSource Heard = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public static readonly TaskCompletionSource Completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public static int CompletedCount;

    public static void OnStateChanged(object? sender, SpeechToTextStateChangedEventArgs e) => Console.WriteLine($"StateChanged: {e.State}");

    public static void OnUpdated(object? sender, SpeechToTextRecognitionResultUpdatedEventArgs e)
    {
        Console.WriteLine($"RecognitionResultUpdated: \"{e.RecognitionResult}\"");
        Heard.TrySetResult();
    }

    public static void OnCompleted(object? sender, SpeechToTextRecognitionResultCompletedEventArgs e)
    {
        Interlocked.Increment(ref CompletedCount);
        Console.WriteLine($"RecognitionResultCompleted: IsSuccessful={e.RecognitionResult.IsSuccessful}, Text=\"{e.RecognitionResult.Text}\", Exception={e.RecognitionResult.Exception?.Message ?? "none"}");
        Completed.TrySetResult();
    }
}

sealed class UiThread : SynchronizationContext
{
    readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> queue = [];

    public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));

    public static int Run(Func<Task<int>> run)
    {
        var context = new UiThread();
        SetSynchronizationContext(context);
        var task = run();
        task.ContinueWith(_ => context.queue.CompleteAdding(), TaskScheduler.Default);
        foreach (var (callback, state) in context.queue.GetConsumingEnumerable())
        {
            callback(state);
        }

        return task.GetAwaiter().GetResult();
    }
}
