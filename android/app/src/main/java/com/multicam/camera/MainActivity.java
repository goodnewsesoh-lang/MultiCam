package com.multicam.camera;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.content.DialogInterface;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.hardware.Sensor;
import android.hardware.SensorEvent;
import android.hardware.SensorEventListener;
import android.hardware.SensorManager;
import android.net.wifi.WifiInfo;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.Vibrator;
import android.text.InputFilter;
import android.view.GestureDetector;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.ScaleGestureDetector;
import android.view.Surface;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.SeekBar;
import android.widget.ScrollView;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.UUID;

public class MainActivity extends Activity
        implements SurfaceHolder.Callback, CameraSource.Listener {

    private static final int LIVE = Color.rgb(239, 56, 74);
    private static final int GOOD = Color.rgb(46, 204, 133);
    private static final int WARN = Color.rgb(245, 176, 54);
    private static final int PANEL = Color.argb(190, 20, 24, 34);

    private final Handler ui = new Handler(Looper.getMainLooper());
    private SharedPreferences prefs;
    private CameraSource camera;
    private StreamClient client;
    private WifiManager.MulticastLock multicastLock;

    private FrameLayout root;
    private SurfaceView preview;
    private TextView status;
    private TextView onAir;
    private TextView hint;
    private View tally;
    private GuideView guide;
    private TextView lockLabel;
    private TextView note;
    private View flash;
    private LinearLayout brightPanel;
    private Button guidesButton;
    private Button steadyButton;
    private Button focusButton;
    private boolean locked;
    private boolean liveNow;
    private SensorManager sensors;
    private float smoothTilt;
    private LinearLayout messageBox;
    private TextView messageText;
    private TextView messageMore;
    private final ArrayList<Object[]> messages = new ArrayList<Object[]>();   // {id, text}
    private byte[] lastCaps;
    private boolean surfaceReady;
    private boolean resumed;
    private int previewWidth = 4;
    private int previewHeight = 3;

    private final Runnable watchRotation = new Runnable() {
        @Override public void run() {
            camera.setDisplayDegrees(displayDegrees());
            ui.postDelayed(this, 500);
        }
    };

    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        prefs = getSharedPreferences("multicam", MODE_PRIVATE);
        if (prefs.getString("id", null) == null) {
            prefs.edit().putString("id", UUID.randomUUID().toString()).apply();
        }
        camera = new CameraSource(this);
        camera.setSteady(prefs.getBoolean("steady", true));
        buildScreen();
        if (Build.VERSION.SDK_INT >= 23
                && checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[] { Manifest.permission.CAMERA }, 1);
        }
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    private GradientDrawable rounded(int color, int radius) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(color);
        d.setCornerRadius(dp(radius));
        return d;
    }

    private TextView label(String text, int size) {
        TextView v = new TextView(this);
        v.setText(text);
        v.setTextColor(Color.WHITE);
        v.setTextSize(size);
        v.setPadding(dp(14), dp(8), dp(14), dp(8));
        v.setBackground(rounded(PANEL, 18));
        return v;
    }

    private Button button(String text, View.OnClickListener click) {
        Button b = new Button(this);
        b.setText(text);
        b.setTextColor(Color.WHITE);
        b.setTextSize(13);
        b.setAllCaps(false);
        b.setBackground(rounded(PANEL, 14));
        b.setMinHeight(0);
        b.setMinimumHeight(0);
        b.setOnClickListener(click);
        return b;
    }

    private void buildScreen() {
        root = new FrameLayout(this) {
            @Override protected void onSizeChanged(int w, int h, int oldW, int oldH) {
                super.onSizeChanged(w, h, oldW, oldH);
                post(new Runnable() {
                    @Override public void run() { fitPreview(); }
                });
            }
        };
        root.setBackgroundColor(Color.BLACK);

        preview = new SurfaceView(this);
        preview.getHolder().addCallback(this);
        root.addView(preview, new FrameLayout.LayoutParams(-1, -1, Gravity.CENTER));

        guide = new GuideView(this);
        guide.setMode(prefs.getInt("guides", 0));
        root.addView(guide, new FrameLayout.LayoutParams(-1, -1, Gravity.CENTER));

        tally = new View(this);
        root.addView(tally, new FrameLayout.LayoutParams(-1, -1));

        // pinch to zoom, tap to focus
        final ScaleGestureDetector pinch = new ScaleGestureDetector(this, new ScaleGestureDetector.SimpleOnScaleGestureListener() {
            @Override public boolean onScale(ScaleGestureDetector detector) {
                if (!locked) camera.zoomBy(detector.getScaleFactor());
                return true;
            }
        });
        final GestureDetector taps = new GestureDetector(this, new GestureDetector.SimpleOnGestureListener() {
            @Override public boolean onSingleTapConfirmed(MotionEvent e) {
                tapToFocus(e.getX(), e.getY());
                return true;
            }
        });
        root.setOnTouchListener(new View.OnTouchListener() {
            @Override public boolean onTouch(View v, MotionEvent e) {
                pinch.onTouchEvent(e);
                if (!pinch.isInProgress()) taps.onTouchEvent(e);
                return true;
            }
        });

        status = label("Starting...", 14);
        FrameLayout.LayoutParams top = new FrameLayout.LayoutParams(-2, -2, Gravity.TOP | Gravity.START);
        top.setMargins(dp(14), dp(14), 0, 0);
        root.addView(status, top);

        onAir = label("ON AIR", 18);
        onAir.setBackground(rounded(LIVE, 18));
        onAir.setVisibility(View.GONE);
        FrameLayout.LayoutParams middle = new FrameLayout.LayoutParams(-2, -2, Gravity.TOP | Gravity.CENTER_HORIZONTAL);
        middle.setMargins(0, dp(14), 0, 0);
        root.addView(onAir, middle);

        lockLabel = label("Controls locked by the laptop", 12);
        lockLabel.setTextColor(WARN);
        lockLabel.setVisibility(View.GONE);
        FrameLayout.LayoutParams lockTop = new FrameLayout.LayoutParams(-2, -2, Gravity.TOP | Gravity.END);
        lockTop.setMargins(0, dp(14), dp(14), 0);
        root.addView(lockLabel, lockTop);

        note = label("", 14);
        note.setVisibility(View.GONE);
        FrameLayout.LayoutParams noteLow = new FrameLayout.LayoutParams(-2, -2, Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL);
        noteLow.setMargins(dp(100), 0, dp(120), dp(14));
        root.addView(note, noteLow);

        hint = label("", 13);
        hint.setVisibility(View.GONE);
        FrameLayout.LayoutParams low = new FrameLayout.LayoutParams(-2, -2, Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL);
        low.setMargins(dp(14), 0, dp(120), dp(14));
        root.addView(hint, low);

        brightPanel = new LinearLayout(this);
        brightPanel.setOrientation(LinearLayout.HORIZONTAL);
        brightPanel.setGravity(Gravity.CENTER_VERTICAL);
        brightPanel.setBackground(rounded(PANEL, 18));
        brightPanel.setPadding(dp(14), dp(8), dp(14), dp(8));
        brightPanel.setVisibility(View.GONE);
        brightPanel.setClickable(true);
        TextView dark = new TextView(this);
        dark.setText("Darker");
        dark.setTextColor(Color.WHITE);
        dark.setTextSize(12);
        brightPanel.addView(dark);
        SeekBar bar = new SeekBar(this);
        bar.setMax(200);
        bar.setProgress(100);
        bar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar seekBar, int progress, boolean fromUser) {
                if (fromUser && !locked) camera.applySetting('E', progress - 100);
            }
            @Override public void onStartTrackingTouch(SeekBar seekBar) { }
            @Override public void onStopTrackingTouch(SeekBar seekBar) { }
        });
        brightPanel.addView(bar, new LinearLayout.LayoutParams(dp(220), -2));
        TextView light = new TextView(this);
        light.setText("Brighter");
        light.setTextColor(Color.WHITE);
        light.setTextSize(12);
        brightPanel.addView(light);
        FrameLayout.LayoutParams brightLow = new FrameLayout.LayoutParams(-2, -2, Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL);
        brightLow.setMargins(dp(100), 0, dp(120), dp(64));
        root.addView(brightPanel, brightLow);

        messageBox = new LinearLayout(this);
        messageBox.setClickable(true);
        messageBox.setOrientation(LinearLayout.VERTICAL);
        messageBox.setBackground(rounded(Color.argb(235, 20, 24, 34), 20));
        messageBox.setPadding(dp(20), dp(16), dp(20), dp(16));
        messageBox.setVisibility(View.GONE);
        TextView from = new TextView(this);
        from.setText("MESSAGE FROM THE LAPTOP");
        from.setTextColor(Color.rgb(139, 149, 170));
        from.setTextSize(12);
        messageBox.addView(from);
        messageText = new TextView(this);
        messageText.setTextColor(Color.WHITE);
        messageText.setTextSize(26);
        messageText.setPadding(0, dp(8), 0, dp(12));
        // long messages scroll inside a limited height so the OK button is always on screen
        ScrollView messageScroll = new ScrollView(this) {
            @Override protected void onMeasure(int w, int h) {
                int limit = Math.max(dp(60), root.getHeight() * 45 / 100);
                super.onMeasure(w, MeasureSpec.makeMeasureSpec(limit, MeasureSpec.AT_MOST));
            }
        };
        messageScroll.addView(messageText);
        messageBox.addView(messageScroll, new LinearLayout.LayoutParams(-1, -2));
        messageMore = new TextView(this);
        messageMore.setTextColor(WARN);
        messageMore.setTextSize(13);
        messageBox.addView(messageMore);
        LinearLayout answers = new LinearLayout(this);
        answers.setOrientation(LinearLayout.HORIZONTAL);
        Button ok = button("OK", new View.OnClickListener() {
            @Override public void onClick(View v) { answerMessage(2); }
        });
        ok.setBackground(rounded(GOOD, 14));
        ok.setTextSize(18);
        Button cannot = button("Can't", new View.OnClickListener() {
            @Override public void onClick(View v) { answerMessage(3); }
        });
        cannot.setTextSize(18);
        LinearLayout.LayoutParams okParams = new LinearLayout.LayoutParams(0, dp(56), 2);
        okParams.setMargins(0, 0, dp(10), 0);
        answers.addView(ok, okParams);
        answers.addView(cannot, new LinearLayout.LayoutParams(0, dp(56), 1));
        messageBox.addView(answers, new LinearLayout.LayoutParams(-1, -2));
        FrameLayout.LayoutParams centre = new FrameLayout.LayoutParams(-1, -2, Gravity.CENTER_VERTICAL | Gravity.START);
        centre.setMargins(dp(100), 0, dp(120), 0);
        root.addView(messageBox, centre);

        LinearLayout side = new LinearLayout(this);
        side.setOrientation(LinearLayout.VERTICAL);
        addSide(side, button("Flip", new View.OnClickListener() {
            @Override public void onClick(View v) { flip(); }
        }));
        addSide(side, button("Light", new View.OnClickListener() {
            @Override public void onClick(View v) { if (allowControls()) camera.toggleTorch(); }
        }));
        addSide(side, button("Zoom +", new View.OnClickListener() {
            @Override public void onClick(View v) { if (allowControls()) camera.zoom(1); }
        }));
        addSide(side, button("Zoom -", new View.OnClickListener() {
            @Override public void onClick(View v) { if (allowControls()) camera.zoom(-1); }
        }));
        addSide(side, button("Settings", new View.OnClickListener() {
            @Override public void onClick(View v) { settings(); }
        }));
        FrameLayout.LayoutParams right = new FrameLayout.LayoutParams(dp(96), -2, Gravity.END | Gravity.CENTER_VERTICAL);
        right.setMargins(0, 0, dp(12), 0);
        root.addView(side, right);

        LinearLayout left = new LinearLayout(this);
        left.setOrientation(LinearLayout.VERTICAL);
        addSide(left, button("Photo", new View.OnClickListener() {
            @Override public void onClick(View v) { photo(); }
        }));
        guidesButton = button("", new View.OnClickListener() {
            @Override public void onClick(View v) { cycleGuides(); }
        });
        addSide(left, guidesButton);
        steadyButton = button("", new View.OnClickListener() {
            @Override public void onClick(View v) { toggleSteady(); }
        });
        addSide(left, steadyButton);
        addSide(left, button("Bright", new View.OnClickListener() {
            @Override public void onClick(View v) { toggleBrightPanel(); }
        }));
        focusButton = button("Auto focus", new View.OnClickListener() {
            @Override public void onClick(View v) { camera.releaseFocus(); }
        });
        focusButton.setVisibility(View.GONE);
        addSide(left, focusButton);
        FrameLayout.LayoutParams leftSide = new FrameLayout.LayoutParams(dp(84), -2, Gravity.START | Gravity.CENTER_VERTICAL);
        leftSide.setMargins(dp(12), 0, 0, 0);
        root.addView(left, leftSide);
        showGuidesLabel();
        showSteadyLabel(true);

        flash = new View(this);
        flash.setBackgroundColor(Color.WHITE);
        flash.setAlpha(0f);
        root.addView(flash, new FrameLayout.LayoutParams(-1, -1));
        flash.setClickable(false);

        setContentView(root);
    }

    private void addSide(LinearLayout side, Button b) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(-1, dp(48));
        p.setMargins(0, dp(4), 0, dp(4));
        side.addView(b, p);
    }

    private void fitPreview() {
        int w = root.getWidth();
        int h = root.getHeight();
        if (w == 0 || h == 0) return;
        float scale = Math.min((float) w / previewWidth, (float) h / previewHeight);
        ViewGroup.LayoutParams p = preview.getLayoutParams();
        int pw = Math.round(previewWidth * scale);
        int ph = Math.round(previewHeight * scale);
        if (p.width != pw || p.height != ph) {
            p.width = pw;
            p.height = ph;
            preview.setLayoutParams(p);
        }
        ViewGroup.LayoutParams g = guide.getLayoutParams();
        if (g.width != pw || g.height != ph) {
            g.width = pw;
            g.height = ph;
            guide.setLayoutParams(g);
        }
    }

    private int displayDegrees() {
        int r = getWindowManager().getDefaultDisplay().getRotation();
        if (r == Surface.ROTATION_90) return 90;
        if (r == Surface.ROTATION_180) return 180;
        if (r == Surface.ROTATION_270) return 270;
        return 0;
    }

    private boolean allowed() {
        return Build.VERSION.SDK_INT < 23
                || checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED;
    }

    private void startCamera() {
        if (!resumed || !surfaceReady) return;
        if (!allowed()) {
            showHint("Allow camera access: tap Settings, or enable it in the phone's app settings.");
            return;
        }
        showHint(null);
        camera.open(preview.getHolder(), prefs.getBoolean("front", false),
                prefs.getBoolean("hd", false), displayDegrees());
    }

    private void flip() {
        prefs.edit().putBoolean("front", !camera.isFront()).apply();
        startCamera();
    }

    private void startStream() {
        stopStream();
        final StreamClient[] mine = new StreamClient[1];
        mine[0] = new StreamClient(prefs.getString("id", "phone"), phoneName(), prefs.getString("host", ""),
                camera, new StreamClient.Listener() {
            // messages from an old connection are ignored
            private void post(final Runnable r) {
                ui.post(new Runnable() {
                    @Override public void run() { if (client == mine[0]) r.run(); }
                });
            }
            @Override public void onSearching() {
                post(new Runnable() {
                    @Override public void run() {
                        setLocked(false);
                        String host = prefs.getString("host", "");
                        showStatus(host.length() == 0 ? "Searching for laptop..." : "Connecting to " + host + "...", WARN);
                    }
                });
            }
            @Override public void onConnected(final String laptop) {
                post(new Runnable() {
                    @Override public void run() { showStatus("Connected  -  " + phoneName(), GOOD); }
                });
            }
            @Override public void onLive(final boolean live) {
                post(new Runnable() {
                    @Override public void run() { showLive(live); }
                });
            }
            @Override public void onCommand(final char command) {
                post(new Runnable() {
                    @Override public void run() {
                        if (command == 'S') flip();
                        else camera.zoom(command == '+' ? 1 : -1);
                    }
                });
            }
            @Override public void onMessage(final int id, final String text) {
                post(new Runnable() {
                    @Override public void run() { showMessage(id, text); }
                });
            }
            @Override public void onSetting(final char key, final int value) {
                if (key == 'U') {
                    post(new Runnable() {
                        @Override public void run() { setLocked(value != 0); }
                    });
                } else if (key == 'Q') {
                    post(new Runnable() {
                        @Override public void run() { photo(); }
                    });
                } else {
                    // the camera has its own thread, so this can be applied right away
                    camera.applySetting(key, value);
                }
            }
        });
        client = mine[0];
        if (lastCaps != null) client.setCaps(lastCaps);
        client.start();
        sendDeviceStatus();
        ui.removeCallbacks(statusTick);
        ui.postDelayed(statusTick, 5000);
    }

    private void showMessage(int id, String text) {
        messages.add(new Object[] { Integer.valueOf(id), text });
        try {
            Vibrator vibrator = (Vibrator) getSystemService(Context.VIBRATOR_SERVICE);
            if (vibrator != null) vibrator.vibrate(new long[] { 0, 250, 120, 250 }, -1);
        } catch (Exception ignored) { }
        refreshMessage();
    }

    private void refreshMessage() {
        if (messages.isEmpty()) {
            messageBox.setVisibility(View.GONE);
            return;
        }
        messageText.setText((String) messages.get(0)[1]);
        int more = messages.size() - 1;
        messageMore.setText(more > 0 ? more + " more waiting" : "");
        messageBox.setVisibility(View.VISIBLE);
    }

    /** status: 2 OK, 3 can't. */
    private void answerMessage(int status) {
        if (messages.isEmpty()) return;
        Object[] message = messages.remove(0);
        if (client != null) client.reply(((Integer) message[0]).intValue(), status);
        refreshMessage();
    }

    private void stopStream() {
        ui.removeCallbacks(statusTick);
        if (client != null) client.stop();
        client = null;
        showLive(false);
    }

    private String phoneName() {
        return prefs.getString("name", Build.MODEL);
    }

    private void showStatus(String text, int color) {
        status.setText("●  " + text);
        status.setTextColor(color);
    }

    private void showHint(String text) {
        hint.setText(text == null ? "" : text);
        hint.setVisibility(text == null ? View.GONE : View.VISIBLE);
    }

    private void showLive(boolean live) {
        liveNow = live;
        onAir.setVisibility(live ? View.VISIBLE : View.GONE);
        if (live) {
            GradientDrawable border = new GradientDrawable();
            border.setColor(Color.TRANSPARENT);
            border.setStroke(dp(8), LIVE);
            tally.setBackground(border);
        } else {
            tally.setBackground(null);
        }
    }

    private boolean allowControls() {
        if (!locked) return true;
        showNote("The laptop has locked the camera controls.");
        return false;
    }

    private void setLocked(boolean value) {
        locked = value;
        lockLabel.setVisibility(value ? View.VISIBLE : View.GONE);
        if (value) brightPanel.setVisibility(View.GONE);
    }

    private final Runnable hideNote = new Runnable() {
        @Override public void run() { note.setVisibility(View.GONE); }
    };

    private void showNote(String text) {
        note.setText(text);
        note.setVisibility(View.VISIBLE);
        ui.removeCallbacks(hideNote);
        ui.postDelayed(hideNote, 3500);
    }

    private void tapToFocus(float x, float y) {
        if (brightPanel.getVisibility() == View.VISIBLE) {
            brightPanel.setVisibility(View.GONE);
            return;
        }
        if (messageBox.getVisibility() == View.VISIBLE) return;
        if (!allowControls()) return;
        int px = Math.round(x - preview.getLeft());
        int py = Math.round(y - preview.getTop());
        if (px < 0 || py < 0 || px > preview.getWidth() || py > preview.getHeight()) return;
        guide.showFocus(px, py);
        camera.focusAt(px, py, preview.getWidth(), preview.getHeight());
    }

    private void toggleBrightPanel() {
        if (!allowControls()) return;
        brightPanel.setVisibility(brightPanel.getVisibility() == View.VISIBLE ? View.GONE : View.VISIBLE);
    }

    private void cycleGuides() {
        int next = (guide.getMode() + 1) % 3;
        guide.setMode(next);
        prefs.edit().putInt("guides", next).apply();
        showGuidesLabel();
    }

    private void showGuidesLabel() {
        int mode = guide.getMode();
        guidesButton.setText(mode == GuideView.OFF ? "Guides: off" : mode == GuideView.THIRDS ? "Guides: grid" : "Guides: level");
    }

    private void toggleSteady() {
        if (!allowControls()) return;
        if (lastCaps == null || (lastCaps[0] & 64) == 0) {
            showNote("This phone has no steady mode.");
            return;
        }
        boolean on = !prefs.getBoolean("steady", true);
        prefs.edit().putBoolean("steady", on).apply();
        camera.setSteady(on);
        showSteadyLabel(true);
    }

    private void showSteadyLabel(boolean known) {
        boolean has = lastCaps != null && (lastCaps[0] & 64) != 0;
        if (known && lastCaps != null && !has) steadyButton.setText("Steady: n/a");
        else steadyButton.setText(prefs.getBoolean("steady", true) ? "Steady: on" : "Steady: off");
        steadyButton.setAlpha(lastCaps != null && !has ? 0.5f : 1f);
    }

    /** Saves a photo in the gallery. If this camera is on air, a quick copy of the live picture is saved, so the projector picture never freezes. */
    private void photo() {
        if (Build.VERSION.SDK_INT >= 23 && Build.VERSION.SDK_INT < 29
                && checkSelfPermission(Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[] { Manifest.permission.WRITE_EXTERNAL_STORAGE }, 2);
            return;
        }
        CameraSource.PhotoListener listener = new CameraSource.PhotoListener() {
            @Override public void onPhoto(final byte[] jpeg, final int quarterTurns, final boolean full) {
                new Thread(new Runnable() {
                    @Override public void run() {
                        String problem = null;
                        try {
                            PhotoSaver.save(MainActivity.this, jpeg, quarterTurns);
                        } catch (Exception e) {
                            problem = "The photo could not be saved: " + e.getMessage();
                        } catch (OutOfMemoryError e) {
                            problem = "The phone ran out of memory for this photo.";
                        }
                        final String result = problem;
                        final boolean quick = !full;
                        ui.post(new Runnable() {
                            @Override public void run() { photoDone(result, quick); }
                        });
                    }
                }, "photo-save").start();
            }
            @Override public void onPhotoError(final String message) {
                ui.post(new Runnable() {
                    @Override public void run() { showNote(message); }
                });
            }
        };
        if (liveNow) {
            camera.quickPhoto(listener);
        } else {
            showNote("Taking the photo... hold still");
            camera.takePhoto(listener);
        }
    }

    private void photoDone(String problem, boolean quick) {
        if (problem != null) {
            showNote(problem);
            return;
        }
        flash.setAlpha(0.8f);
        flash.animate().alpha(0f).setDuration(250).start();
        try {
            Vibrator vibrator = (Vibrator) getSystemService(Context.VIBRATOR_SERVICE);
            if (vibrator != null) vibrator.vibrate(60);
        } catch (Exception ignored) { }
        showNote(quick ? "Saved in Pictures/MultiCam (quick copy, the camera is on air)" : "Photo saved in Pictures/MultiCam");
    }

    private final Runnable statusTick = new Runnable() {
        @Override public void run() {
            sendDeviceStatus();
            ui.postDelayed(this, 5000);
        }
    };

    /** Tells the laptop how much battery is left and how strong the Wi-Fi is. */
    private void sendDeviceStatus() {
        if (client == null) return;
        int percent = 255;
        boolean charging = false;
        try {
            Intent battery = registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
            if (battery != null) {
                int level = battery.getIntExtra("level", -1);
                int scale = battery.getIntExtra("scale", 100);
                if (level >= 0 && scale > 0) percent = Math.min(100, level * 100 / scale);
                charging = battery.getIntExtra("plugged", 0) != 0;
            }
        } catch (Exception ignored) { }
        int bars = 255;
        try {
            WifiManager wifi = (WifiManager) getApplicationContext().getSystemService(Context.WIFI_SERVICE);
            WifiInfo info = wifi == null ? null : wifi.getConnectionInfo();
            if (info != null && info.getNetworkId() != -1) bars = WifiManager.calculateSignalLevel(info.getRssi(), 5);
        } catch (Exception ignored) { }
        client.setStatus(percent, charging, bars);
    }

    private final SensorEventListener tilt = new SensorEventListener() {
        @Override public void onSensorChanged(SensorEvent event) {
            float x = event.values[0];
            float y = event.values[1];
            float sx;
            float sy;
            int rotation = getWindowManager().getDefaultDisplay().getRotation();
            if (rotation == Surface.ROTATION_90) { sx = -y; sy = x; }
            else if (rotation == Surface.ROTATION_180) { sx = -x; sy = -y; }
            else if (rotation == Surface.ROTATION_270) { sx = y; sy = -x; }
            else { sx = x; sy = y; }
            if (Math.sqrt(sx * sx + sy * sy) < 3f) return;     // lying flat: no sense of up
            float angle = (float) Math.toDegrees(Math.atan2(-sx, sy));
            smoothTilt = smoothTilt * 0.8f + angle * 0.2f;
            guide.setTilt(smoothTilt);
        }
        @Override public void onAccuracyChanged(Sensor sensor, int accuracy) { }
    };

    private void settings() {
        if (!allowed()) requestPermissions(new String[] { Manifest.permission.CAMERA }, 1);
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(dp(20), dp(8), dp(20), 0);

        final EditText name = new EditText(this);
        name.setSingleLine(true);
        name.setFilters(new InputFilter[] { new InputFilter.LengthFilter(30) });
        name.setText(phoneName());
        name.setHint("Camera name, e.g. Altar");
        final EditText host = new EditText(this);
        host.setSingleLine(true);
        host.setText(prefs.getString("host", ""));
        host.setHint("Laptop address (leave empty for automatic)");
        final CheckBox hd = new CheckBox(this);
        hd.setText("Higher quality (needs strong Wi-Fi)");
        hd.setChecked(prefs.getBoolean("hd", false));
        box.addView(name);
        box.addView(host);
        box.addView(hd);

        android.widget.ScrollView scroll = new android.widget.ScrollView(this);
        scroll.addView(box);
        new AlertDialog.Builder(this)
                .setTitle("Settings")
                .setView(scroll)
                .setPositiveButton("Save", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface dialog, int which) {
                        String n = name.getText().toString().trim();
                        prefs.edit()
                                .putString("name", n.length() == 0 ? Build.MODEL : n)
                                .putString("host", host.getText().toString().trim())
                                .putBoolean("hd", hd.isChecked())
                                .apply();
                        if (resumed) {
                            startCamera();
                            startStream();
                        }
                    }
                })
                .setNegativeButton("Cancel", null)
                .show();
    }

    @Override
    protected void onResume() {
        super.onResume();
        resumed = true;
        hideBars();
        WifiManager wifi = (WifiManager) getApplicationContext().getSystemService(Context.WIFI_SERVICE);
        if (wifi != null) {
            // some phones ignore the laptop's announcement without this
            multicastLock = wifi.createMulticastLock("multicam");
            multicastLock.setReferenceCounted(false);
            multicastLock.acquire();
        }
        startCamera();
        startStream();
        ui.post(watchRotation);
        sensors = (SensorManager) getSystemService(Context.SENSOR_SERVICE);
        if (sensors != null) {
            Sensor accelerometer = sensors.getDefaultSensor(Sensor.TYPE_ACCELEROMETER);
            if (accelerometer != null) sensors.registerListener(tilt, accelerometer, SensorManager.SENSOR_DELAY_UI);
        }
    }

    @Override
    protected void onPause() {
        resumed = false;
        ui.removeCallbacks(watchRotation);
        if (sensors != null) sensors.unregisterListener(tilt);
        stopStream();
        camera.close();
        if (multicastLock != null && multicastLock.isHeld()) multicastLock.release();
        super.onPause();
    }

    @Override
    protected void onDestroy() {
        camera.quit();
        super.onDestroy();
    }

    @Override
    public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (focused) hideBars();
    }

    private void hideBars() {
        getWindow().getDecorView().setSystemUiVisibility(
                View.SYSTEM_UI_FLAG_FULLSCREEN | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
                        | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY);
    }

    @Override
    public void onRequestPermissionsResult(int code, String[] permissions, int[] results) {
        if (code == 2) {
            if (results.length > 0 && results[0] == PackageManager.PERMISSION_GRANTED) photo();
            else showNote("Photos cannot be saved without permission to use storage.");
            return;
        }
        startCamera();
    }

    @Override
    public void surfaceCreated(SurfaceHolder holder) {
        surfaceReady = true;
        startCamera();
    }

    @Override
    public void surfaceChanged(SurfaceHolder holder, int format, int w, int h) { }

    @Override
    public void surfaceDestroyed(SurfaceHolder holder) {
        surfaceReady = false;
        camera.close();
    }

    @Override
    public void onCameraReady(final int w, final int h) {
        ui.post(new Runnable() {
            @Override public void run() {
                lastCaps = camera.getCaps();
                if (client != null) client.setCaps(lastCaps);
                showSteadyLabel(true);
                previewWidth = w;
                previewHeight = h;
                showHint(null);
                fitPreview();
            }
        });
    }

    @Override
    public void onFocusLocked(final boolean held, final boolean success) {
        ui.post(new Runnable() {
            @Override public void run() {
                focusButton.setVisibility(held ? View.VISIBLE : View.GONE);
                if (held) guide.focusDone(success);
                else if (!success) showNote("This phone cannot focus on a tapped spot.");
            }
        });
    }

    @Override
    public void onCameraError(final String message) {
        ui.post(new Runnable() {
            @Override public void run() { showHint(message); }
        });
    }
}
