# Vermix

WPF (.NET 8) app that runs a disposable, isolated Windows sandbox built from the host's own Windows install.

## Decisions
- Our own app on Windows' Hyper-V sandbox engine (the `Containers-DisposableClientVM` feature, driven through a generated `.wsb` file). The owner picked this over full Hyper-V VMs (needs an ISO, ~20 GB each). Writing our own hypervisor was ruled out.
- The drop folder (`%LOCALAPPDATA%\Vermix\Vermix Drop`) is mapped **read-only**, internet is **off** by default, and mic, camera and printer are always off.
- Standard-user mode: a logon command makes the user `Tester` and opens a cmd as that user. Tester gets a copy of the drop folder taken at logon.

## Building and testing
- `.\publish.ps1 -Test` builds into `dist` and runs `--selftest` (config and copy checks, log in `%TEMP%\vermix-selftest.log`). `.\publish.ps1` archives and replaces `Vermix.exe`.
- `Vermix.exe --smoke <png>` opens off-screen without focus, renders the window to a PNG and exits. Use it to check the look instead of screenshots.

## Untested (as of 1.0.0, the sandbox engine wasn't enabled on the dev PC)
- Set up (elevated feature install), Restart, launching the sandbox, process detection and Close sandbox.
- Standard-user mode inside the sandbox.
- Real drag and drop onto the window.
