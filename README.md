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

## Set up each phone
Copy the apk to the phone and install it (allow "unknown apps" if asked), then allow the camera.

**Updates install over the old app** once the permanent signing key is set up (see below). If the
file is named `MultiCam-Camera-TEMPORARY-KEY.apk`, uninstall the old app first.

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

## Messages to the cameramen
Open the **Messages** tab, choose **All cameras** or one camera, and type a message (Enter sends).
It appears in large letters on that phone with a vibration until the cameraman taps **OK** or
**Can't**. Quick messages send with one click. Right-click one to edit or remove it, or type
something and press **+ Save typed text**. The laptop shows Delivered, Seen or Can't do it for each camera.
Messages never appear in the picture sent to EasyWorship.

## Picture controls
Open the **Picture** tab, choose a camera, and change brightness, white balance, locks, light,
flip and zoom from the laptop. Settings are saved for each phone and sent again when it connects.
Buttons that are greyed out are not supported by that phone.

## Snapshots

Press **S** or click **Snapshot** to save a picture (JPG) of what is on air. Right-click any camera
and choose **Snapshot this camera** to save that camera instead. Cameras that are not on air only
send a half-size preview, so their snapshots are smaller. Pictures go to `Pictures\MultiCam`;
the **Open folder** button appears after each snapshot.

## Recording
Open the **Record** tab or press **Record** at the bottom. MultiCam records what is on air as MP4
(H.264, no sound yet) into **Videos\MultiCam**, with a new file every 5, 10 or 20 minutes. The
sizes are about 450, 675 and 900 MB per hour for Small, Good and Better. Recording uses the
encoder built into Windows, so nothing else is needed. If the power goes off, only the file being
recorded at that moment is lost. Lyrics and scriptures from EasyWorship are not in the recording.

## Permanent signing key (once)
In the repository open **Settings, Secrets and variables, Actions, New repository secret**.
Name: `SIGNING_PASSPHRASE`. Value: the passphrase you were given. Then re-run the build.
Keep the passphrase safe: without it, later builds cannot update phones that already have the app.

Keep the phone app open on screen, held sideways, and keep phones charging for long programs.
If a phone cannot find the laptop, type the laptop address (shown at the top of MultiCam)
into the phone's **Settings**.

Anyone on the same network can connect a camera, so use a Wi-Fi password. A new camera is
never put on air by itself.

The virtual camera uses [Softcam](https://github.com/tshino/softcam) (MIT license).
