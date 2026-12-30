package com.multicam.camera;

import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Matrix;
import android.media.MediaScannerConnection;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.provider.MediaStore;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

/** Saves a photo in the phone's gallery, in a MultiCam album. */
public final class PhotoSaver {
    private PhotoSaver() { }

    /** quarterTurns: how many quarter turns clockwise the picture must be turned (0 for a full photo, which is already upright). */
    public static String save(Context context, byte[] jpeg, int quarterTurns) throws IOException {
        byte[] data = jpeg;
        if (quarterTurns % 4 != 0) {
            Bitmap source = BitmapFactory.decodeByteArray(jpeg, 0, jpeg.length);
            if (source == null) throw new IOException("The picture could not be read.");
            Matrix matrix = new Matrix();
            matrix.postRotate((quarterTurns % 4) * 90);
            Bitmap turned = Bitmap.createBitmap(source, 0, 0, source.getWidth(), source.getHeight(), matrix, true);
            ByteArrayOutputStream out = new ByteArrayOutputStream(jpeg.length);
            turned.compress(Bitmap.CompressFormat.JPEG, 95, out);
            data = out.toByteArray();
            if (turned != source) turned.recycle();
            source.recycle();
        }
        String name = "MultiCam " + new SimpleDateFormat("yyyy-MM-dd HH-mm-ss", Locale.US).format(new Date()) + ".jpg";
        if (Build.VERSION.SDK_INT >= 29) {
            ContentResolver resolver = context.getContentResolver();
            ContentValues values = new ContentValues();
            values.put(MediaStore.Images.Media.DISPLAY_NAME, name);
            values.put(MediaStore.Images.Media.MIME_TYPE, "image/jpeg");
            values.put(MediaStore.Images.Media.RELATIVE_PATH, Environment.DIRECTORY_PICTURES + "/MultiCam");
            values.put(MediaStore.Images.Media.IS_PENDING, 1);
            Uri uri = resolver.insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, values);
            if (uri == null) throw new IOException("The gallery would not take the picture.");
            OutputStream out = resolver.openOutputStream(uri);
            if (out == null) throw new IOException("The gallery would not take the picture.");
            try {
                out.write(data);
            } finally {
                out.close();
            }
            ContentValues done = new ContentValues();
            done.put(MediaStore.Images.Media.IS_PENDING, 0);
            resolver.update(uri, done, null, null);
        } else {
            File folder = new File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_PICTURES), "MultiCam");
            if (!folder.exists() && !folder.mkdirs()) throw new IOException("The folder Pictures/MultiCam could not be made.");
            File file = new File(folder, name);
            FileOutputStream out = new FileOutputStream(file);
            try {
                out.write(data);
            } finally {
                out.close();
            }
            MediaScannerConnection.scanFile(context, new String[] { file.getAbsolutePath() }, new String[] { "image/jpeg" }, null);
        }
        return name;
    }
}
