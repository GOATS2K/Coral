# 512: Fixed the server crashing on a Mac while it analyses music

## In the app now

On this Mac (M1 Pro, macOS 27.2.1), inside the agent's sandbox:

- **Main's build**: started with a copy of `.kiruna/scratch-api.sh` on port 47120, then `POST /api/albums/{id}/analyse`
  on one album. The server ended 2 s later with a segmentation fault (exit 139).
- **The current release** (`coral-v2.1.0-beta.2-macos-arm64.zip`, with CoreML) on an empty data folder with 3 tracks,
  on port 47121: it scanned them, queued them for analysis, and ended with exit 139 after 6 s. The test library is
  newer than beta.2's database, so beta.2 refuses to open it.
- **Alone**: a small program (`work/probe`) runs only `OnnxSessions.Choose` and `ProviderCheck`, on the main thread,
  with coral-2 EffNet and MusiCNN. With CoreML on `ALL` compute units it ends with exit 139 every time. On
  `CPUAndGPU`, `CPUAndNeuralEngine` and `CPUOnly`, CoreML fails with an ordinary error ("Failed to create MLModel,
  error: Error in declaring output embeddings") and Coral falls back to the CPU.
- A CoreML cache folder that can be written (`ModelCacheDirectory` in the task folder) changes nothing.
- One track or several makes no difference. The crash comes in the first CoreML call of the GPU check, before any
  track runs. Every start that analyses something crashes in the same place.

**The frame.** All 11 crash reports of this crash stop in the same place: 9 `Coral.Api-*.ips` (7 from earlier agent
tasks, 2 mine) and 2 from the probe:

```
_platform_memmove                                      (libsystem_platform)   x0 (destination) = 0x0, x2 = 6 MB
Espresso::dummy_blob_container::__copy_from_host       (Espresso)
EspressoLight::espresso_plan::__copy_inputs
-[MLNeuralNetworkEngine evaluateInputs:...]            (CoreML)
-[MLDelegateModel predictionFromFeatures:options:error:]
onnxruntime::coreml::Execution::Predict                (libonnxruntime)
OrtApis::Run  <-  ProviderCheck.RunOnce
```

CoreML copies EffNet's input batch (128 patches, 6 MB) into a buffer that does not exist (address 0).

**Why the sandbox.** In the sandbox Metal finds no GPU. The first probe loaded only Metal, and Apple says a macOS
program must link CoreGraphics to get a default device, so its nil could have had that cause. `work/metal.py` repeats
it, each way in a new process:

| Loaded | Call | Result in the sandbox |
|---|---|---|
| Metal | `MTLCreateSystemDefaultDevice` | nil |
| CoreGraphics, then Metal | `MTLCreateSystemDefaultDevice` | nil |
| CoreGraphics, then Metal | `MTLCopyAllDevices` | an empty list |

So the missing GPU is not a missing CoreGraphics. The likely chain: no Metal device, so no GPU buffer, so CoreML writes
to address 0. The link from "no device" to "null buffer" is inferred from the frame; CoreML's source is closed.

**Outside the sandbox** I could not run anything (`dangerouslyDisableSandbox` is off). What points to normal Macs being
fine: every crash report comes from an agent's process, CoreML was measured on this M1 Pro on 2026-12-22
(`inference-onnx-csharp.md`), and the beta.2 release's `Server (osx-arm64) / Check` ran sound analysis on a Mac runner
and passed (run 51348475471). Its log is for admins only, so I can't see whether CoreML or the CPU ran there.

It is not in our use of ONNX Runtime:
- The probe crashes on the main thread with nothing else running, so worker threads and `GpuRunner` are ruled out.
- No session is freed while a call runs (`RunGate`), and the probe frees nothing before the crash.
- A cache folder that can be written changes nothing.

**Conclusion:** the crash is reproduced only in the sandbox, and nothing shows that a beta tester can meet it. The check
on a normal Mac (Tests, below) settles it.

## Goal

When Metal finds no GPU, Coral skips CoreML before the first CoreML call and analyses on the CPU. The scratch server
in a Mac host task then uses the CPU by itself, with no `CORAL_Inference__Device=Cpu`. A normal Mac keeps CoreML: a wrong
"no GPU" there would halve the speed and make Settings say "Coral can’t use this GPU."

## What changes

1. **`src/lib/Coral.Inference/GpuRuntime/AppleGpu.cs`** (already the wrapper for the Mac's chip name):
   `HasMetalGpu()` counts the devices of `MTLCopyAllDevices` (Metal/MTLDevice.h), with `CFArrayGetCount` and
   `CFRelease` (CoreFoundation) on the list. It is used in place of `MTLCreateSystemDefaultDevice` because it lists
   every GPU and does not depend on a main display, which a server over SSH may not have.
   - **CoreGraphics is loaded first**, with `NativeLibrary.Load`. A comment says why: Metal needs it in the process,
     and Coral.Api is a console program that does not link it. Coral must not count on ONNX Runtime's library to bring
     it in (it links Cocoa), because this check can run before that library loads.
   - The functions are `[DllImport]`s, as the class's `sysctlbyname` is (`[LibraryImport]` would turn on unsafe code for
     the whole project). No pointer leaves the class. The answer is kept after the first call.
   - Only an empty list, or none at all, means "no GPU". If a framework or function can't be loaded, CoreML is tried as today.
2. **`src/lib/Coral.Inference/OnnxSessions.cs`**:
   - `IProviderSource` gets `string? Unusable(ExecutionProvider provider) => null`, a default method. The three test
     fakes need no change.
   - `OrtProviderSource` answers "Metal finds no GPU on this Mac" for CoreML when `AppleGpu.HasMetalGpu()` is false.
   - `Choose` asks it before it opens the candidate. The candidate is skipped, and its reason joins the others in
     `FallbackReason`.
3. **Nothing new in Settings.** `InferenceService` already reports a CPU fallback (`ReportProvider(false)`), so
   Settings › Sound analysis shows the Mac's GPU as `NotUsed`, with the words Coral has for a GPU it can't use.
4. **`tests/lib/Coral.Inference.Tests/GpuProviderTests.cs`**: skips with that reason in place of failing.
5. **`docs/plans/inference-onnx-csharp.md`**: one line under CoreML on the Metal check.
6. **`docs/plans/457-…md`**: the line on `CORAL_Inference__Device=Cpu` in the sandbox gets a pointer to this plan.
7. **Note 561** is replaced with a note that says why the sandbox crashed CoreML and that Coral now skips it there.

## Copy

Every line is a log line. Nothing new shows in the apps.

- — → "Metal finds no GPU on this Mac" (the CoreML part of `FallbackReason`). The whole log line becomes
  "Analysis runs on the CPU: no GPU could be used (CoreML: Metal finds no GPU on this Mac).", in the form the
  CUDA and DirectML reasons already have.

## Tests

- **Unit** (`OnnxSessionsTests`): a fake source with CUDA and CoreML available, where CoreML is unusable. CoreML is
  never opened and the check never runs for it. The result is the CPU, and the reason names CoreML. A second test has
  CUDA unusable and CoreML usable, and CoreML wins.
- **Unit** (`InferenceDeviceTests`): with `Auto` and CoreML unusable, the log line says the CPU and gives the reason.
- **The probe again** in the sandbox, with `AppleGpu.HasMetalGpu()` printed: false, and no crash.
- **Real server**: the branch's scratch server (on 47120, in the sandbox) with no `CORAL_Inference__Device`. One
  album is analysed to the end, the log has the CPU line, `GET /api/gpu` says `NotUsed`, and no new `Coral.Api-*.ips`
  appears.
- `dotnet test tests/lib/Coral.Inference.Tests` and `tests/lib/Coral.Services.Tests`.
- **A normal Mac, before the merge** (this can't run from the task):
  1. The user runs `python3 -I ~/.kiruna/jobs/512/work/metal.py plan` in Terminal. It loads the same frameworks and
     makes the same call as `HasMetalGpu()`. It must print `count 1` or more. This can be done now, before any code.
     Once more over `ssh localhost`, if SSH is on, covers a server with no screen session.
  2. The user starts the branch's server on the Mac and analyses an album. The log must say "Analysis runs on the GPU
     with ONNX Runtime's CoreML provider."
  If either fails, the PR is not merged and the check is changed.

## Open questions

- A guard for a crash that Metal's answer doesn't predict (Coral notes that the last start died during CoreML and then
  uses the CPU) is left out. No real Mac has shown such a crash. It would not help the sandbox either, because each
  scratch server starts with a new data folder. Add it only if a beta tester meets a CoreML crash.
- Should `check-server.py` on osx-arm64 require `GET /api/gpu` to say `InUse` after the analysis? It would catch a wrong
  "no GPU" on every release. I would add it, once we know that the Mac runner gives Metal a GPU (it may be a VM).
- The PR is `internal`: people on a normal Mac notice nothing.
