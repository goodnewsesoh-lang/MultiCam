package com.multicam.camera;

import android.graphics.ImageFormat;
import android.graphics.Rect;
import android.graphics.YuvImage;
import android.hardware.Camera;
import android.os.Handler;
import android.os.HandlerThread;
import android.view.SurfaceHolder;

import java.io.ByteArrayOutputStream;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

/** Runs the phone camera on its own thread and hands pictures to the stream. */
@SuppressWarnings("deprecation")
public class CameraSource implements StreamClient.Source, Camera.PreviewCallback {

    public interface Listener {
        void onCameraReady(int width, int height);
        void onCameraError(String message);
    }

    private final HandlerThread thread = new HandlerThread("camera");
    private final Handler handler;
    private final Listener listener;

    // used only on the camera thread
    private Camera camera;
    private int sensorOrientation;
    // picture settings chosen on the laptop; they stay when the camera is flipped or restarted
    private int wantBrightness;
    private int wantWhiteBalance;
    private boolean wantExposureLock;
    private boolean wantWhiteLock;
    private boolean wantFocusLock;
    private volatile byte[] caps = new byte[4];

    // shared with the stream thread, guarded by "lock"
    private final Object lock = new Object();
    private byte[] pending = new byte[0];
    private boolean wanted;
    private boolean hasPending;
    private int width;
    private int height;
    private int pendingWidth;
    private int pendingHeight;
    private int pendingTurns;
    private int turns;

    // used only on the stream thread
    private byte[] working = new byte[0];
    private byte[] small = new byte[0];
    private final ByteArrayOutputStream jpeg = new ByteArrayOutputStream(128 * 1024);

    private volatile boolean front;
    private volatile int displayDegrees;

    public CameraSource(Listener listener) {
        this.listener = listener;
        thread.start();
        handler = new Handler(thread.getLooper());
    }

    public boolean isFront() { return front; }

    /** What this camera can do: flags, white balance modes, 0, 0. See windows/Server.cs. */
    public byte[] getCaps() { return caps; }

    public void open(final SurfaceHolder holder, final boolean useFront, final boolean hd, final int degrees) {
        front = useFront;
        displayDegrees = degrees;
        handler.post(new Runnable() {
            @Override public void run() { openNow(holder, useFront, hd); }
        });
    }

    private void openNow(SurfaceHolder holder, boolean useFront, boolean hd) {
        closeNow();
        try {
            int count = Camera.getNumberOfCameras();
            if (count == 0) throw new IllegalStateException("no camera");
            int chosen = 0;
            Camera.CameraInfo info = new Camera.CameraInfo();
            for (int i = 0; i < count; i++) {
                Camera.getCameraInfo(i, info);
                if ((info.facing == Camera.CameraInfo.CAMERA_FACING_FRONT) == useFront) {
                    chosen = i;
                    break;
                }
            }
            Camera.getCameraInfo(chosen, info);
            front = info.facing == Camera.CameraInfo.CAMERA_FACING_FRONT;
            sensorOrientation = info.orientation;
            camera = Camera.open(chosen);

            Camera.Parameters p = camera.getParameters();
            Camera.Size size = pickSize(p.getSupportedPreviewSizes(), hd ? 960 : 640, hd ? 720 : 480);
            p.setPreviewSize(size.width, size.height);
            p.setPreviewFormat(ImageFormat.NV21);
            List<String> focus = p.getSupportedFocusModes();
            if (focus != null && focus.contains(Camera.Parameters.FOCUS_MODE_CONTINUOUS_VIDEO)) {
                p.setFocusMode(Camera.Parameters.FOCUS_MODE_CONTINUOUS_VIDEO);
            }
            camera.setParameters(p);
            caps = readCaps(p);
            try {
                // the laptop's picture settings; if the phone refuses them, the camera still starts
                Camera.Parameters wanted = camera.getParameters();
                applyWanted(wanted);
                camera.setParameters(wanted);
            } catch (Exception ignored) { }
            synchronized (lock) {
                width = size.width;
                height = size.height;
                hasPending = false;
            }
            applyRotation();
            camera.setPreviewDisplay(holder);
            int bytes = size.width * size.height * 3 / 2;
            camera.addCallbackBuffer(new byte[bytes]);
            camera.addCallbackBuffer(new byte[bytes]);
            camera.setPreviewCallbackWithBuffer(this);
            camera.startPreview();
            listener.onCameraReady(size.width, size.height);
        } catch (Exception e) {
            closeNow();
            listener.onCameraError("Camera could not start. Close other camera apps, then reopen MultiCam.");
        }
    }

    /** Closest to the wanted size, preferring the same 4:3 shape as the projector output. */
    private static Camera.Size pickSize(List<Camera.Size> sizes, int w, int h) {
        Camera.Size best = sizes.get(0);
        double bestScore = Double.MAX_VALUE;
        for (Camera.Size s : sizes) {
            double shape = Math.abs((double) s.width / s.height - (double) w / h);
            double area = Math.abs((double) s.width * s.height - (double) w * h) / (w * h);
            double score = area + shape * 2;
            if (s.width % 4 == 0 && s.height % 2 == 0 && score < bestScore) {
                best = s;
                bestScore = score;
            }
        }
        return best;
    }

    public void setDisplayDegrees(final int degrees) {
        if (degrees == displayDegrees) return;
        displayDegrees = degrees;
        handler.post(new Runnable() {
            @Override public void run() {
                try { applyRotation(); } catch (Exception ignored) { }
            }
        });
    }

    private void applyRotation() {
        if (camera == null) return;
        int shown;
        int sent;
        if (front) {
            sent = (sensorOrientation + displayDegrees) % 360;
            shown = (360 - sent) % 360;
        } else {
            sent = (sensorOrientation - displayDegrees + 360) % 360;
            shown = sent;
        }
        camera.setDisplayOrientation(shown);
        synchronized (lock) { turns = sent / 90; }
    }

    public void zoom(final int direction) {
        handler.post(new Runnable() {
            @Override public void run() {
                try {
                    if (camera == null) return;
                    Camera.Parameters p = camera.getParameters();
                    if (!p.isZoomSupported()) return;
                    int step = Math.max(1, p.getMaxZoom() / 10);
                    int next = p.getZoom() + direction * step;
                    p.setZoom(Math.max(0, Math.min(p.getMaxZoom(), next)));
                    camera.setParameters(p);
                } catch (Exception ignored) { }
            }
        });
    }

    public void toggleTorch() {
        handler.post(new Runnable() {
            @Override public void run() { toggleTorchNow(); }
        });
    }

    private void toggleTorchNow() {
        try {
            if (camera == null) return;
            Camera.Parameters p = camera.getParameters();
            List<String> modes = p.getSupportedFlashModes();
            if (modes == null || !modes.contains(Camera.Parameters.FLASH_MODE_TORCH)) return;
            boolean on = Camera.Parameters.FLASH_MODE_TORCH.equals(p.getFlashMode());
            p.setFlashMode(on ? Camera.Parameters.FLASH_MODE_OFF : Camera.Parameters.FLASH_MODE_TORCH);
            camera.setParameters(p);
        } catch (Exception ignored) { }
    }

    /**
     * A picture setting from the laptop: E brightness (-100 to 100), W white balance (0 to 4),
     * X brightness lock, Y colour lock, F focus lock, J light on/off.
     */
    public void applySetting(final char key, final int value) {
        handler.post(new Runnable() {
            @Override public void run() {
                if (key == 'E') wantBrightness = Math.max(-100, Math.min(100, value));
                else if (key == 'W') wantWhiteBalance = value;
                else if (key == 'X') wantExposureLock = value != 0;
                else if (key == 'Y') wantWhiteLock = value != 0;
                else if (key == 'F') wantFocusLock = value != 0;
                else if (key == 'J') { toggleTorchNow(); return; }
                else return;
                try {
                    if (camera == null) return;
                    Camera.Parameters p = camera.getParameters();
                    applyWanted(p);
                    camera.setParameters(p);
                } catch (Exception ignored) { }
            }
        });
    }

    private static String whiteBalanceName(int mode) {
        switch (mode) {
            case 1: return Camera.Parameters.WHITE_BALANCE_DAYLIGHT;
            case 2: return Camera.Parameters.WHITE_BALANCE_CLOUDY_DAYLIGHT;
            case 3: return Camera.Parameters.WHITE_BALANCE_INCANDESCENT;
            case 4: return Camera.Parameters.WHITE_BALANCE_FLUORESCENT;
            default: return Camera.Parameters.WHITE_BALANCE_AUTO;
        }
    }

    /** Puts the laptop's settings into the parameters. A setting this phone lacks is skipped. */
    private void applyWanted(Camera.Parameters p) {
        int min = p.getMinExposureCompensation();
        int max = p.getMaxExposureCompensation();
        if (min != max) {
            float steps = wantBrightness >= 0 ? wantBrightness * max / 100f : wantBrightness * -min / 100f;
            p.setExposureCompensation(Math.round(steps));
        }
        List<String> balances = p.getSupportedWhiteBalance();
        String balance = whiteBalanceName(wantWhiteBalance);
        if (balances != null && balances.contains(balance)) p.setWhiteBalance(balance);
        if (p.isAutoExposureLockSupported()) p.setAutoExposureLock(wantExposureLock);
        if (p.isAutoWhiteBalanceLockSupported()) p.setAutoWhiteBalanceLock(wantWhiteLock);
        List<String> focus = p.getSupportedFocusModes();
        if (focus != null) {
            String mode = wantFocusLock ? Camera.Parameters.FOCUS_MODE_AUTO : Camera.Parameters.FOCUS_MODE_CONTINUOUS_VIDEO;
            if (focus.contains(mode)) p.setFocusMode(mode);
        }
    }

    private static byte[] readCaps(Camera.Parameters p) {
        int flags = 0;
        if (p.isAutoExposureLockSupported()) flags |= 1;
        if (p.isAutoWhiteBalanceLockSupported()) flags |= 2;
        List<String> flash = p.getSupportedFlashModes();
        if (flash != null && flash.contains(Camera.Parameters.FLASH_MODE_TORCH)) flags |= 4;
        if (p.isZoomSupported()) flags |= 8;
        if (p.getMinExposureCompensation() != p.getMaxExposureCompensation()) flags |= 16;
        List<String> focus = p.getSupportedFocusModes();
        if (focus != null && focus.contains(Camera.Parameters.FOCUS_MODE_AUTO)
                && focus.contains(Camera.Parameters.FOCUS_MODE_CONTINUOUS_VIDEO)) flags |= 32;
        int balanceMask = 0;
        List<String> balances = p.getSupportedWhiteBalance();
        if (balances != null) {
            for (int i = 0; i < 5; i++) {
                if (balances.contains(whiteBalanceName(i))) balanceMask |= 1 << i;
            }
        }
        return new byte[] { (byte) flags, (byte) balanceMask, 0, 0 };
    }

    /** Stops the camera and waits, so the screen can safely go away. */
    public void close() {
        final CountDownLatch done = new CountDownLatch(1);
        handler.post(new Runnable() {
            @Override public void run() {
                closeNow();
                done.countDown();
            }
        });
        try { done.await(1500, TimeUnit.MILLISECONDS); } catch (InterruptedException ignored) { }
    }

    public void quit() {
        close();
        thread.quit();
    }

    private void closeNow() {
        synchronized (lock) { hasPending = false; }
        if (camera == null) return;
        try {
            camera.setPreviewCallbackWithBuffer(null);
            camera.stopPreview();
        } catch (Exception ignored) { }
        camera.release();
        camera = null;
    }

    @Override
    public void onPreviewFrame(byte[] data, Camera source) {
        if (data == null) return;
        synchronized (lock) {
            if (wanted && data.length >= width * height * 3 / 2) {
                if (pending.length != data.length) pending = new byte[data.length];
                System.arraycopy(data, 0, pending, 0, data.length);
                pendingWidth = width;
                pendingHeight = height;
                pendingTurns = turns;
                hasPending = true;
                wanted = false;
                lock.notifyAll();
            }
        }
        source.addCallbackBuffer(data);
    }

    @Override
    public synchronized StreamClient.Frame next(boolean live) throws InterruptedException {
        int w;
        int h;
        int quarterTurns;
        synchronized (lock) {
            wanted = true;
            if (!hasPending) lock.wait(200);
            if (!hasPending) return null;
            byte[] swap = working;
            working = pending;
            pending = swap;
            hasPending = false;
            w = pendingWidth;
            h = pendingHeight;
            quarterTurns = pendingTurns;
        }
        byte[] picture = working;
        if (!live) {
            // quarter-size preview for the multiview
            int sw = (w / 2) & ~1;
            int sh = (h / 2) & ~1;
            shrink(working, w, h, sw, sh);
            picture = small;
            w = sw;
            h = sh;
        }
        jpeg.reset();
        new YuvImage(picture, ImageFormat.NV21, w, h, null)
                .compressToJpeg(new Rect(0, 0, w, h), live ? 75 : 50, jpeg);
        StreamClient.Frame frame = new StreamClient.Frame();
        frame.jpeg = jpeg.toByteArray();
        frame.length = frame.jpeg.length;
        frame.quarterTurns = quarterTurns;
        return frame;
    }

    private void shrink(byte[] from, int w, int h, int sw, int sh) {
        int needed = sw * sh * 3 / 2;
        if (small.length != needed) small = new byte[needed];
        int out = 0;
        for (int y = 0; y < sh; y++) {
            int row = y * 2 * w;
            for (int x = 0; x < sw; x++) small[out++] = from[row + x * 2];
        }
        for (int y = 0; y < sh / 2; y++) {
            int row = w * h + y * 2 * w;
            for (int x = 0; x < sw; x += 2) {
                small[out++] = from[row + x * 2];
                small[out++] = from[row + x * 2 + 1];
            }
        }
    }
}
