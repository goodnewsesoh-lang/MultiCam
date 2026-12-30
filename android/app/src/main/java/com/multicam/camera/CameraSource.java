package com.multicam.camera;

import android.graphics.ImageFormat;
import android.graphics.Matrix;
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
        /** The tap-to-focus lock was set (true) or released (false). */
        void onFocusLocked(boolean locked, boolean success);
    }

    /** A finished photo. A full photo carries its own turning; a quick one needs quarterTurns applied. */
    public interface PhotoListener {
        void onPhoto(byte[] jpeg, int quarterTurns, boolean full);
        void onPhotoError(String message);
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
    private boolean wantSteady = true;
    private boolean tapFocused;
    private boolean photoBusy;
    private int previewBytes;
    private int sentDegrees;
    private volatile int shownDegrees;
    private volatile byte[] caps = new byte[4];
    private volatile PhotoListener quickListener;
    private final Object zoomLock = new Object();
    private float zoomAccum = 1f;
    private boolean zoomPosted;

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
            tapFocused = false;
            photoBusy = false;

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
            try {
                // photos: the biggest size with the same shape as the picture on the screen, with high quality
                Camera.Parameters photo = camera.getParameters();
                Camera.Size picture = pickPicture(photo.getSupportedPictureSizes(), size.width, size.height);
                if (picture != null) photo.setPictureSize(picture.width, picture.height);
                photo.setJpegQuality(95);
                camera.setParameters(photo);
            } catch (Exception ignored) { }
            synchronized (lock) {
                width = size.width;
                height = size.height;
                hasPending = false;
            }
            applyRotation();
            camera.setPreviewDisplay(holder);
            int bytes = size.width * size.height * 3 / 2;
            previewBytes = bytes;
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

    /** The biggest picture (up to 12 megapixels) that has the same shape as the live picture. */
    private static Camera.Size pickPicture(List<Camera.Size> sizes, int previewW, int previewH) {
        if (sizes == null || sizes.isEmpty()) return null;
        double shape = (double) previewW / previewH;
        Camera.Size best = null;
        for (Camera.Size s : sizes) {
            long area = (long) s.width * s.height;
            if (area > 12500000L) continue;
            if (Math.abs((double) s.width / s.height - shape) > 0.03) continue;
            if (best == null || area > (long) best.width * best.height) best = s;
        }
        if (best == null) {
            for (Camera.Size s : sizes) {
                long area = (long) s.width * s.height;
                if (area > 12500000L) continue;
                if (best == null || area > (long) best.width * best.height) best = s;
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
        shownDegrees = shown;
        sentDegrees = sent;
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

    /** Pinch zoom: factor above 1 zooms in. Many pinch events are combined into one change. */
    public void zoomBy(float factor) {
        synchronized (zoomLock) {
            zoomAccum *= factor;
            if (zoomPosted) return;
            zoomPosted = true;
        }
        handler.postDelayed(new Runnable() {
            @Override public void run() {
                float f;
                synchronized (zoomLock) {
                    f = zoomAccum;
                    zoomAccum = 1f;
                    zoomPosted = false;
                }
                try {
                    if (camera == null) return;
                    Camera.Parameters p = camera.getParameters();
                    if (!p.isZoomSupported()) return;
                    List<Integer> ratios = p.getZoomRatios();
                    int now = p.getZoom();
                    double target = ratios.get(now) * (double) f;
                    int best = now;
                    double bestGap = Double.MAX_VALUE;
                    for (int i = 0; i < ratios.size(); i++) {
                        double gap = Math.abs(ratios.get(i) - target);
                        if (gap < bestGap) { bestGap = gap; best = i; }
                    }
                    if (best != now) {
                        p.setZoom(best);
                        camera.setParameters(p);
                    }
                } catch (Exception ignored) { }
            }
        }, 40);
    }

    /** Tap to focus: x and y are where the finger touched, inside a view of the given size. */
    public void focusAt(final float x, final float y, final int viewW, final int viewH) {
        handler.post(new Runnable() {
            @Override public void run() {
                try {
                    if (camera == null || viewW <= 0 || viewH <= 0) return;
                    Matrix matrix = new Matrix();
                    matrix.setScale(front ? -1 : 1, 1);
                    matrix.postRotate(shownDegrees);
                    matrix.postScale(viewW / 2000f, viewH / 2000f);
                    matrix.postTranslate(viewW / 2f, viewH / 2f);
                    Matrix inverse = new Matrix();
                    if (!matrix.invert(inverse)) return;
                    float[] point = { x, y };
                    inverse.mapPoints(point);
                    int cx = Math.round(point[0]);
                    int cy = Math.round(point[1]);
                    Rect box = new Rect(clampArea(cx - 120), clampArea(cy - 120), clampArea(cx + 120), clampArea(cy + 120));

                    Camera.Parameters p = camera.getParameters();
                    List<String> modes = p.getSupportedFocusModes();
                    if (modes == null || !modes.contains(Camera.Parameters.FOCUS_MODE_AUTO) || p.getMaxNumFocusAreas() <= 0) {
                        listener.onFocusLocked(false, false);
                        return;
                    }
                    List<Camera.Area> areas = new java.util.ArrayList<Camera.Area>();
                    areas.add(new Camera.Area(box, 1000));
                    p.setFocusAreas(areas);
                    if (p.getMaxNumMeteringAreas() > 0) p.setMeteringAreas(areas);
                    p.setFocusMode(Camera.Parameters.FOCUS_MODE_AUTO);
                    camera.setParameters(p);
                    tapFocused = true;
                    camera.autoFocus(new Camera.AutoFocusCallback() {
                        @Override public void onAutoFocus(boolean success, Camera c) {
                            listener.onFocusLocked(true, success);
                        }
                    });
                } catch (Exception e) {
                    listener.onFocusLocked(false, false);
                }
            }
        });
    }

    private static int clampArea(int value) {
        return Math.max(-1000, Math.min(1000, value));
    }

    /** Goes back to automatic focus after a tap-to-focus. */
    public void releaseFocus() {
        handler.post(new Runnable() {
            @Override public void run() {
                tapFocused = false;
                try {
                    if (camera == null) return;
                    camera.cancelAutoFocus();
                    Camera.Parameters p = camera.getParameters();
                    try { p.setFocusAreas(null); } catch (Exception ignored) { }
                    try { p.setMeteringAreas(null); } catch (Exception ignored) { }
                    applyWanted(p);
                    camera.setParameters(p);
                } catch (Exception ignored) { }
                listener.onFocusLocked(false, true);
            }
        });
    }

    public void setSteady(final boolean on) {
        handler.post(new Runnable() {
            @Override public void run() {
                wantSteady = on;
                try {
                    if (camera == null) return;
                    Camera.Parameters p = camera.getParameters();
                    applyWanted(p);
                    camera.setParameters(p);
                } catch (Exception ignored) { }
            }
        });
    }

    /** Takes a full-size photo. The picture freezes for a moment while the phone saves it. */
    public void takePhoto(final PhotoListener result) {
        handler.post(new Runnable() {
            @Override public void run() {
                if (camera == null) { result.onPhotoError("The camera is not ready."); return; }
                if (photoBusy) return;
                photoBusy = true;
                boolean canFocus = false;
                try {
                    List<String> modes = camera.getParameters().getSupportedFocusModes();
                    canFocus = modes != null && modes.contains(Camera.Parameters.FOCUS_MODE_AUTO);
                } catch (Exception ignored) { }
                if (tapFocused || !canFocus) {
                    shoot(result);
                    return;
                }
                final boolean[] taken = new boolean[1];
                final Runnable once = new Runnable() {
                    @Override public void run() {
                        if (taken[0]) return;
                        taken[0] = true;
                        shoot(result);
                    }
                };
                handler.postDelayed(once, 2500);          // some phones never answer the focus call
                try {
                    camera.autoFocus(new Camera.AutoFocusCallback() {
                        @Override public void onAutoFocus(boolean success, Camera c) { once.run(); }
                    });
                } catch (Exception e) {
                    once.run();
                }
            }
        });
    }

    private void shoot(final PhotoListener result) {
        try {
            Camera.Parameters p = camera.getParameters();
            p.setRotation(sentDegrees);
            camera.setParameters(p);
        } catch (Exception ignored) { }
        try {
            camera.takePicture(null, null, new Camera.PictureCallback() {
                @Override public void onPictureTaken(byte[] data, Camera c) {
                    restartPreview();
                    photoBusy = false;
                    if (data == null) result.onPhotoError("The phone did not give a picture.");
                    else result.onPhoto(data, 0, true);
                }
            });
        } catch (Exception e) {
            photoBusy = false;
            restartPreview();
            result.onPhotoError("The photo could not be taken.");
        }
    }

    private void restartPreview() {
        try {
            if (camera == null) return;
            camera.setPreviewCallbackWithBuffer(this);
            camera.addCallbackBuffer(new byte[previewBytes]);
            camera.addCallbackBuffer(new byte[previewBytes]);
            camera.startPreview();
        } catch (Exception ignored) { }
    }

    /** A copy of the live picture, saved without freezing it. It is as sharp as the live picture, not a full photo. */
    public void quickPhoto(PhotoListener result) {
        quickListener = result;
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
            String mode = (wantFocusLock || tapFocused) ? Camera.Parameters.FOCUS_MODE_AUTO : Camera.Parameters.FOCUS_MODE_CONTINUOUS_VIDEO;
            if (focus.contains(mode)) p.setFocusMode(mode);
        }
        try {
            if (p.isVideoStabilizationSupported()) p.setVideoStabilization(wantSteady);
        } catch (Exception ignored) { }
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
        try {
            if (p.isVideoStabilizationSupported()) flags |= 64;
        } catch (Exception ignored) { }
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
        PhotoListener quick = quickListener;
        if (quick != null && data.length >= width * height * 3 / 2) {
            quickListener = null;
            try {
                ByteArrayOutputStream still = new ByteArrayOutputStream(256 * 1024);
                new YuvImage(data, ImageFormat.NV21, width, height, null)
                        .compressToJpeg(new Rect(0, 0, width, height), 95, still);
                quick.onPhoto(still.toByteArray(), turns, false);
            } catch (Exception e) {
                quick.onPhotoError("The picture could not be saved.");
            }
        }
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
