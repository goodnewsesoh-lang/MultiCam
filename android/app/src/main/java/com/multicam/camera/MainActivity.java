package com.multicam.camera;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.content.DialogInterface;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.Vibrator;
import android.text.InputFilter;
import android.view.Gravity;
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

        tally = new View(this);
        root.addView(tally, new FrameLayout.LayoutParams(-1, -1));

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

        hint = label("", 13);
        hint.setVisibility(View.GONE);
        FrameLayout.LayoutParams low = new FrameLayout.LayoutParams(-2, -2, Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL);
        low.setMargins(dp(14), 0, dp(120), dp(14));
        root.addView(hint, low);

        messageBox = new LinearLayout(this);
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
        centre.setMargins(dp(16), 0, dp(120), 0);
        root.addView(messageBox, centre);

        LinearLayout side = new LinearLayout(this);
        side.setOrientation(LinearLayout.VERTICAL);
        addSide(side, button("Flip", new View.OnClickListener() {
            @Override public void onClick(View v) { flip(); }
        }));
        addSide(side, button("Light", new View.OnClickListener() {
            @Override public void onClick(View v) { camera.toggleTorch(); }
        }));
        addSide(side, button("Zoom +", new View.OnClickListener() {
            @Override public void onClick(View v) { camera.zoom(1); }
        }));
        addSide(side, button("Zoom -", new View.OnClickListener() {
            @Override public void onClick(View v) { camera.zoom(-1); }
        }));
        addSide(side, button("Settings", new View.OnClickListener() {
            @Override public void onClick(View v) { settings(); }
        }));
        FrameLayout.LayoutParams right = new FrameLayout.LayoutParams(dp(96), -2, Gravity.END | Gravity.CENTER_VERTICAL);
        right.setMargins(0, 0, dp(12), 0);
        root.addView(side, right);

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
                // the camera has its own thread, so this can be applied right away
                camera.applySetting(key, value);
            }
        });
        client = mine[0];
        if (lastCaps != null) client.setCaps(lastCaps);
        client.start();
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
    }

    @Override
    protected void onPause() {
        resumed = false;
        ui.removeCallbacks(watchRotation);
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
                previewWidth = w;
                previewHeight = h;
                showHint(null);
                fitPreview();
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
