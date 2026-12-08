# Vermix

A fresh, throwaway Windows in a window, made from the Windows you already have.

Vermix starts a clean copy of your own Windows inside its own virtual machine, in a few seconds. You can install things, test software, or open files you don't trust. When you close it, everything inside is wiped, and nothing that happened in there can reach your real PC.

- **No ISO and no second Windows install.** It boots from your PC's own Windows files (read-only), so it starts quickly and uses almost no disk space.
- **Really isolated.** It runs in a separate Hyper-V virtual machine with its own kernel, the same kind of isolation VirtualBox gives you.
- **Fresh every time.** Every start is a clean Windows, like the day it was installed.
- **Drag files in.** Drop files onto Vermix and they show up in the sandbox. The sandbox can read them but can't change or delete them on your PC.

## Download

Get `Vermix.exe` from the [Releases page](https://github.com/DontGoToCollege/Vermix/releases). It's one portable file and needs no installing.

It needs Windows 10 or 11 **Pro, Enterprise or Education**, with virtualization turned on in the BIOS (on most PCs it already is).

## How to use it

1. Open `Vermix.exe`. The first time, click **Set up Vermix**, say yes when Windows asks for permission, then click **Restart now**. You only do this once.
2. Drag the files you want to test onto the **Drop files here** box. You can also use **Add files...**.
3. Click **Start fresh sandbox**. A new window opens with a clean Windows. Your files are in the **Vermix Drop** folder on its desktop.
4. When you're done, close the sandbox window (or click **Close sandbox**). Everything inside is gone.

### Options

- **Internet access:** off by default, so anything you test can't reach the internet or your home network. Turn it on to download things inside the sandbox.
- **Shared clipboard:** copy files or text on your PC (Ctrl+C) and paste them inside the sandbox (Ctrl+V).
- **Open a standard user:** the sandbox normally runs as an admin. With this on, it also opens a command prompt as a standard user called *Tester*, so you can see how a program behaves without admin rights. Start programs from that window to run them as Tester.

- **Memory:** how much RAM the sandbox gets (4 GB unless you change it).
- **Presets:** saved setups you pick with one click. Vermix comes with *Malware test* (no internet, no clipboard) and *Install test* (internet on). To make your own, set the options, type a name in the Preset box and click **Save**.
- **Run at start:** click **Run at start...** to open dropped files automatically when the sandbox starts, in the order you choose. Make a group (say, *browser url check*), add files to it, and pick when each one starts:
  - **Starts right away:** everything set like this starts together.
  - **After *setup.exe* closes:** waits until that program has finished.
  - **After *setup.exe* and everything it starts close:** for installers that hand off to a second installer and quit early. Vermix waits until all of it is done.

  Tick a group to use it, untick it to keep it for later. Groups remember their files even after you clear the drop folder; drop the same files in again and they work again. Inside the sandbox, `C:\Users\Public\Vermix start-up log.txt` shows what started and finished. Only programs, installers and scripts (.exe, .msi, .ps1, .bat, .cmd) can be waited for.
- **Tools folder:** put portable tools you always want (say, a process monitor) in this folder. They're in every sandbox, in the **Vermix Tools** folder on its desktop.
- **Right-click menu:** turn on *Add 'Open in Vermix'*, then right-click any file in Explorer and choose **Open in Vermix**. A fresh sandbox starts and opens that file. (On Windows 11, it's under *Show more options*.)

Options apply the next time you start the sandbox. Only one sandbox can run at a time; that's a limit of Windows' sandbox engine.

## License

MIT: free for anyone to use, change and share. See [LICENSE](LICENSE).
