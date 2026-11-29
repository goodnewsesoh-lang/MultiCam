# MultiCam

Use several Android phones as cameras, switch between them on a Windows laptop, and show the
chosen one in EasyWorship 2009 through a virtual camera called **MultiCam Camera**.

## Get the builds
Open **Actions**, open the newest run with a green tick, and download from **Artifacts**:

* **MultiCam-Windows** for the laptop (Windows 8 or newer)
* **MultiCam-Phone-App** for each phone (Android 5 or newer)

## Set up the laptop (once)
1. Close EasyWorship and MultiCamTest.
2. Right-click the zip, **Extract All**.
3. Right-click **Install-MultiCam.bat**, **Run as administrator**.

## Set up each phone (once)
Copy `MultiCam-Camera.apk` to the phone and install it (allow "unknown apps" if asked), then
allow the camera. To install a newer build, uninstall the old app first.

## Every time
1. Put the laptop and phones on the same Wi-Fi router or hotspot.
2. Open **MultiCam** on the laptop (normally, not as administrator).
3. Open **EasyWorship** and choose **MultiCam Camera** as the live video feed.
4. Open **MultiCam Camera** on each phone. Each appears with a number.
5. Click a camera, or press its number, to put it on air. The phone shows **ON AIR**.

| Key | Action |
| --- | --- |
| 1 to 9 | put that camera on air |
| 0 or B | black screen on / off |
| F | cut or fade |
| Ctrl + Alt + number | switch while EasyWorship is in front |

Keep the phone app open on screen, held sideways, and keep phones charging for long programs.
If a phone cannot find the laptop, type the laptop address (shown at the top of MultiCam)
into the phone's **Settings**.

Anyone on the same network can connect a camera, so use a Wi-Fi password. A new camera is
never put on air by itself.

The virtual camera uses [Softcam](https://github.com/tshino/softcam) (MIT license).
