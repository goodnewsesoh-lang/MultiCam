package com.multicam.camera;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.view.View;

/** Drawn on top of the camera picture: framing guides, a level line, and the circle where the cameraman tapped to focus. */
public class GuideView extends View {
    public static final int OFF = 0, THIRDS = 1, THIRDS_AND_LEVEL = 2;

    private final Paint line = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint ring = new Paint(Paint.ANTI_ALIAS_FLAG);
    private int mode;
    private float tilt;             // degrees the phone leans, clockwise positive
    private boolean hasTilt;
    private float focusX, focusY;
    private long focusUntil;
    private boolean focusOk;

    public GuideView(Context context) {
        super(context);
        line.setStyle(Paint.Style.STROKE);
        ring.setStyle(Paint.Style.STROKE);
        ring.setStrokeWidth(4f * getResources().getDisplayMetrics().density);
    }

    public int getMode() { return mode; }

    public void setMode(int value) {
        mode = value;
        invalidate();
    }

    public void setTilt(float degrees) {
        tilt = degrees;
        hasTilt = true;
        if (mode == THIRDS_AND_LEVEL) invalidate();
    }

    /** Shows the focus circle for a moment where the finger touched. */
    public void showFocus(float x, float y) {
        focusX = x;
        focusY = y;
        focusOk = false;
        focusUntil = System.currentTimeMillis() + 1800;
        invalidate();
    }

    public void focusDone(boolean success) {
        focusOk = success;
        focusUntil = System.currentTimeMillis() + 1200;
        invalidate();
    }

    @Override
    protected void onDraw(Canvas canvas) {
        float w = getWidth();
        float h = getHeight();
        float density = getResources().getDisplayMetrics().density;
        if (mode != OFF) {
            line.setStrokeWidth(Math.max(1f, density));
            line.setColor(Color.argb(150, 255, 255, 255));
            for (int i = 1; i <= 2; i++) {
                canvas.drawLine(w * i / 3f, 0, w * i / 3f, h, line);
                canvas.drawLine(0, h * i / 3f, w, h * i / 3f, line);
            }
            // the area EasyWorship viewers always see, even on a slightly cropped screen
            line.setColor(Color.argb(90, 255, 255, 255));
            canvas.drawRect(w * 0.05f, h * 0.05f, w * 0.95f, h * 0.95f, line);
        }
        if (mode == THIRDS_AND_LEVEL && hasTilt) {
            boolean level = Math.abs(tilt) < 1.5f;
            line.setStrokeWidth(3f * density);
            line.setColor(level ? Color.rgb(46, 204, 133) : Color.rgb(245, 176, 54));
            canvas.save();
            canvas.rotate(-tilt, w / 2f, h / 2f);
            canvas.drawLine(w * 0.30f, h / 2f, w * 0.70f, h / 2f, line);
            canvas.restore();
            canvas.drawLine(w * 0.46f, h / 2f, w * 0.54f, h / 2f, line);
        }
        long now = System.currentTimeMillis();
        if (now < focusUntil) {
            ring.setColor(focusOk ? Color.rgb(46, 204, 133) : Color.WHITE);
            canvas.drawCircle(focusX, focusY, 36f * density, ring);
            postInvalidateDelayed(60);
        }
    }
}
