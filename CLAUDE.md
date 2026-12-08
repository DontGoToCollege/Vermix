# Vermix

WPF (.NET 8) app that runs a disposable, isolated Windows sandbox built from the host's own Windows install.

## Decisions
- Our own app on Windows' Hyper-V sandbox engine (the `Containers-DisposableClientVM` feature, driven through a generated `.wsb` file). The owner picked this over full Hyper-V VMs (needs an ISO, ~20 GB each). Writing our own hypervisor was ruled out.
- The drop folder (`%LOCALAPPDATA%\Vermix\Vermix Drop`) is mapped **read-only**, internet is **off** by default, and mic, camera and printer are always off.
- Standard-user mode: a logon command makes the user `Tester` and opens a cmd as that user. Tester gets a copy of the drop folder taken at logon.
- One sandbox at a time is the engine's limit (Windows 10 and 11). A "Multi mode" on Hyper-V VMs with differencing disks was offered in Dec 2026; the owner said not now.
- 1.1.0 added memory, presets, a read-only `Vermix Tools` folder, auto-run (ticked drop files run from the logon script, as Tester in standard-user mode) and an HKCU `*\shell\Vermix` right-click entry (`--open <file>`, re-registered at every start so it follows the exe). Stricter isolation (vGPU off, protected client) and a writable results folder were offered and not chosen.

- 1.2.0 replaced auto-run ticks with Run at start groups (`Settings.Groups`; 1.1.0's `AutoRun` list migrates into a "Run at start" group on load). Each step starts right away or after another step in its group, either when that step's process exits or when it and all its child processes exit (`AfterTree`; the step being waited on gets `Track` in the script). `Sandbox.Plan` flattens the ticked groups into index-linked steps, and the logon script polls once a second. Missing files are skipped, and anything waiting on them starts right away.

## Building and testing
- `.\publish.ps1 -Test` builds into `dist` and runs `--selftest` (config and copy checks, log in `%TEMP%\vermix-selftest.log`). `.\publish.ps1` archives and replaces `Vermix.exe`.
- `Vermix.exe --smoke <png>` (or `--smoke-groups <png>` for the Run at start window) opens off-screen without focus, renders the window to a PNG and exits. Use it to check the look instead of screenshots.
- The self-test runs the real start-up script on the PC with hidden batch files, to check the ordering (right away, after close, after the whole process tree).

## Status
- The owner tested 1.0.0 (setup, launch, drop, close) and it works. Process detection confirmed during the 1.1.0 smoke run.
- Untested in a real sandbox: standard-user mode, Run at start groups (the ordering is tested on the host only), the tools folder, the right-click entry and `--open`.
