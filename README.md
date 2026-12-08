# Screenshot to Chat (Windows)

To capture on a laptop and send into a remote chat, follow the [illustrated Remote Desktop setup](#remote-desktop-setup). For a chat on the same PC, use the local setup below.

## Compact window

Click **Collapse** to fold the controls into a small, draggable title bar. Double-click the title bar to expand it again, or choose **Show controls** from the tray menu. Capture shortcuts and the selected delivery mode stay active while collapsed.

## Local setup

Double-click the desktop **Screenshot to Chat** shortcut, or `Launch.cmd`. The launcher builds the standalone Windows executable on first run using the .NET Framework compiler included with Windows. No administrator access is needed. Source is in `ScreenshotChat.cs`; rebuild with `Build.ps1` after closing the utility.

1. Choose a monitor. The non-primary monitor is selected by default.
2. Click **Select chat message box**, then click directly inside this Codex chat's composer within 30 seconds.
3. Return to your activity. Press and release **Ctrl+Shift+S** to capture, focus the saved composer, paste, wait 2.5 seconds, and press Enter.
4. The utility returns keyboard focus to the original activity. It does not move the pointer. It stays minimized; restore it from the taskbar to change settings.

Only one copy of the executable runs. Select the message box again after moving it, switching chats, or restarting the utility. Keep the destination chat open. Existing composer text is sent along with the image. Uncheck automatic paste/send for clipboard-only capture. An optional capture delay is available.

## SSH setup

Use SSH when you want to capture on one Windows computer and submit the image to a chat on another. The receiver needs an active, unlocked Windows desktop with the chat open. The screenshot travels over SSH. The receiver uses its own clipboard to paste the image.

1. Build the updated app on both machines. The capture PC needs Windows OpenSSH Client. The chat PC needs a reachable Windows OpenSSH Server. Use an SSH account that matches the Windows user running the receiver.
2. From the capture PC, confirm that `ssh -o BatchMode=yes -o StrictHostKeyChecking=yes user@chat-pc hostname` succeeds. Verify the server's host key and configure key authentication before using the app. An SSH config alias can supply the username, port and identity.
3. On the chat PC, choose **SSH receiver (chat on this PC)** under **Delivery**, click **Select chat message box**, and click the editable message box. Wait for **Listening for SSH screenshots**.
4. On the capture PC, select **SSH sender (capture on this PC)**, enter the host alias or `user@hostname` in **SSH destination**, and choose the desired **Capture source**. Press **Ctrl+Shift+S** while the local source is active.
5. The sender shows **Screenshot accepted by the SSH receiver** once the receiver has accepted the image. The receiver then verifies focus, pastes, and presses Enter. Check the conversation to confirm submission. Existing text in the selected composer will be sent with the image.

Both apps can stay minimized. For a desktop shortcut, launch the executable with `--ssh-receive` on the chat PC or `--ssh-send user@chat-pc` on the capture PC. Select the chat input again after restarting the receiver. If the receiver is busy or offline, the sender reports a failure. Transfers have a 30-second timeout and a 32 MiB PNG limit. The app streams each image in memory and does not queue failed transfers.

## Remote Desktop setup

Run **Screenshot to Chat on both Windows computers**. The laptop captures the image. The copy inside the RDP session pastes it into the selected chat and presses Enter. Both apps can stay minimized once configured.

### 1. Enable clipboard sharing and open the app

On the laptop, open **Remote Desktop Connection → Show Options → Local Resources**, check **Clipboard**, then connect. Reconnect if you changed this setting for an existing session. Image and application-specific clipboard formats must be allowed by the RDP configuration.

Open the repository folder on each computer and double-click **Launch.cmd**. On first use it builds the app. If upgrading an older installation, exit the app on that computer, run the following command from the updated repository folder, then reopen **Launch.cmd**.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
```

### 2. Select the chat inside the remote session

In the **remote** copy, set **Delivery** at the bottom to **RDP receiver (chat on this PC)**. Open the intended conversation. Click **Select chat message box** in the utility, then click directly where you type messages within 30 seconds. When the status says **Listening for screenshots from the RDP sender**, the receiver is ready. Repeat this selection after restarting the receiver or changing chats.

![Remote copy with RDP receiver selected and the Select chat message box button enabled](docs/images/rdp-receive.png)

### 3. Select the capture source on the laptop

In the **laptop** copy, set **Delivery** to **RDP sender (capture on this PC)**. Under **Capture source**, select **Window:** for a single app or **Monitor:** for the entire display. Click **Refresh** if you opened the source window after starting the utility. **No chat selected** is normal on the sender. The receiver owns the chat selection.

![Laptop copy with RDP sender selected, a monitor chosen as the capture source, and Capture and send enabled](docs/images/rdp-send.png)

### 4. Send a test screenshot

Choose a window you are comfortable sharing and leave the destination composer empty. With the **local source window active**, press and release **Ctrl+Shift+S** once. You can also click **Capture and send** on the laptop. The laptop status confirms the screenshot was copied. Check the remote conversation for the submitted image. Existing draft text in the composer is sent along with the attachment. Keep the RDP connection open.

| If you see this | What to check |
| --- | --- |
| The shortcut does nothing | Click the local source window on the laptop before pressing it, or use the sender's **Capture and send** button. |
| The sender copied the screenshot, but the chat stays empty | Confirm **Clipboard** redirection, the receiver's **Delivery** setting, and its listening status. Read the status on the remote copy for focus or paste errors. |
| The image appears in the composer but stays unsent | Allow the upload to finish, then press Enter once. The receiver waits 2.5 seconds before attempting to submit. |
| The screenshot shows the wrong display or a blank window | Select the intended **Capture source** on the laptop. Keep a window source open and visible, or choose its monitor. |

To stop receiving, close the receiver or change its **Delivery** to **Local chat**. Ordinary copied images are ignored by the receiver. Captures share one clipboard, so allow one delivery to finish before triggering the next.

For repeat use, a shortcut can launch `ScreenshotChat.exe` with `--rdp-send` or `--rdp-receive`. If the app is already open, switch **Delivery** in the running window.

## Verified and limitations

A live 1920x1080 second-monitor image was captured, automatically pasted and submitted into this chat using the shortcut from a local window. Actual arrival was verified. The same synthetic shortcut inside the active full-screen Remote Desktop session was intercepted and did not trigger capture, including after keyboard-hook changes. For the two-PC setup, the laptop shortcut was tested with the local source active. The remote test composer received the PNG and Enter over a live RDP connection.

This implementation briefly switches focus to Codex to paste and send. It cannot guarantee uninterrupted focus in the source activity. Sending waits 2.5 seconds rather than inspecting upload readiness, so slow attachments may need manual submission. Windows focus or integrity restrictions can still prevent automated input; errors appear in the utility.

Screenshots replace clipboard contents and are not saved by the utility. The selected chat app handles uploads. PNG and bitmap clipboard formats are provided. Diagnostics record stages and monitor geometry (no screenshot pixels) in `%LOCALAPPDATA%\ScreenshotToChat\activity.log`. Windows packaged-app file redirection may place these files under the Codex package's LocalCache folder.
## Automatic capture

Set **Interval (seconds)** to 5, 10, or another value from 5 to 3600. Set **Stop after (minutes)** for an optional session timeout; 0 means run until stopped. The capture delay still applies to each capture. Busy captures are skipped without building a queue.

Default shortcuts:
- **Ctrl+Shift+F6** starts automatic capture, with an immediate first capture.
- **Ctrl+Shift+F7** stops automatic capture and cancels a pending capture/send.
- **Ctrl+Shift+S** remains a single capture.

Choose different F1-F12 keys in the Start/Stop dropdowns (Ctrl+Shift stays fixed). Start and stop must differ. Shortcut changes are disabled while running. The window minimizes during automatic mode. Its tray menu provides Show controls, Start automatic, Stop automatic, and Exit. Closing the utility stops capture. Automatic mode never starts on launch.

Select the monitor and chat composer after opening the updated app. With Paste/Enter checked, each capture is sent to that composer. Stopping cannot retract a message already sent; an image pasted before stopping may remain unsent. Changing chats or moving the composer requires selecting it again. The focus-switching and Remote Desktop shortcut limitations above still apply.

Validation: deterministic scheduler checks cover 5s/10s cadence, busy-skip, timeout, stop and restart. A live clipboard-only test captured the second monitor repeatedly at five-second intervals while minimized, then stopped via Ctrl+Shift+F7 from File Explorer. Run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test.ps1` after building for scheduler checks.
## Window capture and stationary pointer (current version)

The **Capture source** dropdown now contains **Monitor:** and **Window:** entries. Use **Refresh** after opening a new window, then choose the browser window you want. This captures that window's bounds, so other windows alongside it are excluded. It captures a window, not a specific browser tab or selected rectangular region. Keep the source window open and not minimized. Windows rendering support varies: some accelerated/protected applications may return blank content; select a monitor if needed. There is no silent full-monitor fallback.

Capture, paste, sending and restoration no longer call mouse movement or click APIs. Select the destination message box once, leaving it focused for a moment so the utility can bind the actual editable field. Subsequent captures use Windows accessibility to focus that same field. Re-select it after changing chats or if the field is recreated. Unsupported/inaccessible inputs stop the operation with an error rather than falling back to a mouse click.

Keyboard focus still briefly moves to the chat and back. A stationary pointer does not make the tool invisible to monitoring software.

Live validation: a 933x826 File Explorer window image was captured and automatically received in the configured Codex chat using the new accessibility focus path. Its successful submission was verified from the attachment; capture/send no longer invokes pointer movement. Browser-specific window rendering remains dependent on the source browser. Automatic mode was left stopped.
