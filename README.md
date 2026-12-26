# `OfflineSpeechToText` on Windows: no `RecognitionResultCompleted` after `StopListenAsync`

On Windows, `OfflineSpeechToText` of CommunityToolkit.Maui never raises `RecognitionResultCompleted` after `StopListenAsync`, so the app doesn't get the final result.

Reported in [CommunityToolkit/Maui#3623](https://github.com/CommunityToolkit/Maui/issues/3623).

This console app listens, waits until something is recognized, calls `StopListenAsync` and waits 20 seconds for the event. It needs Windows with an English speech recognizer, a microphone and the .NET 11 SDK.

```console
dotnet run -c Release
```

Say "Hello world". Actual with 18.0.0 (exit code 1; the recognized text varies):

```text
StartListenAsync: listening
StateChanged: Silence
StateChanged: Listening
StateChanged: Silence
RecognitionResultUpdated: "Hello world or this is a test"
Calling StopListenAsync, state Silence
StopListenAsync returned, state Stopped
RecognitionResultCompleted raised: 0 times
BUG: the app never gets the final result
```

## Other runs

| Command | Result |
|---|---|
| `dotnet run -c Release -- --last-word` | BUG: the app stops right after the last word, like a push-to-talk button, and gets no text at all |
| `dotnet run -c Release -- --last-word-gc` | The same, with a garbage collection right after the stop. CI runs it with the fix, as a check that the result still arrives |
| `dotnet run -c Release -- --silence` | OK: the session ends after 10 seconds of silence, and the event brings the text |
| `dotnet run -c Release -- --engine` | OK: with System.Speech alone, `RecognizeCompleted` follows `RecognizeAsyncStop` within milliseconds |

`--speak` lets the app say the words itself through the default speaker. CI uses it with a virtual audio cable.

## Fix

[`fix.patch`](fix.patch) applies to CommunityToolkit/Maui at `79d37c3`. CI builds `CommunityToolkit.Maui.Core` from that commit without and with it, and runs the same app.

The workflow in `.github/workflows/repro.yml` is green only when the bug shows without the fix, and the control and fix runs are clean.
