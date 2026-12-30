import com.multicam.camera.StreamClient;

import java.awt.Color;
import java.awt.Graphics2D;
import java.awt.image.BufferedImage;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.StandardOpenOption;
import javax.imageio.ImageIO;

/**
 * Three imitation phones that use the app's real network code. Used by the build's self test.
 * Red and Green answer messages with OK, Blue answers "Can't". Everything they receive is
 * written to the log file named in the first argument.
 */
public class FakePhone {
    static File logFile;

    static synchronized void log(String line) {
        try {
            Files.write(logFile.toPath(), (line + "\n").getBytes(StandardCharsets.UTF_8),
                    StandardOpenOption.CREATE, StandardOpenOption.APPEND);
        } catch (Exception e) {
            e.printStackTrace();
        }
    }

    public static void main(String[] args) throws Exception {
        logFile = new File(args[0]);
        String[] names = { "Red", "Green", "Blue" };
        Color[] colors = { new Color(200, 20, 20), new Color(20, 170, 20), new Color(20, 20, 210) };
        for (int i = 0; i < names.length; i++) {
            BufferedImage image = new BufferedImage(640, 480, BufferedImage.TYPE_INT_RGB);
            Graphics2D g = image.createGraphics();
            g.setColor(colors[i]);
            g.fillRect(0, 0, 640, 480);
            g.setColor(Color.WHITE);
            g.fillOval(220, 140, 200, 200);
            g.dispose();
            ByteArrayOutputStream bytes = new ByteArrayOutputStream();
            ImageIO.write(image, "jpg", bytes);
            final byte[] jpeg = bytes.toByteArray();

            StreamClient.Source source = new StreamClient.Source() {
                @Override public StreamClient.Frame next(boolean live) throws InterruptedException {
                    Thread.sleep(10);
                    StreamClient.Frame frame = new StreamClient.Frame();
                    frame.jpeg = jpeg;
                    frame.length = jpeg.length;
                    return frame;
                }
            };
            final String name = names[i];
            final StreamClient[] me = new StreamClient[1];
            StreamClient.Listener listener = new StreamClient.Listener() {
                @Override public void onSearching() { }
                @Override public void onConnected(String laptop) { System.out.println(name + " connected"); }
                @Override public void onLive(boolean live) { }
                @Override public void onCommand(char command) { }
                @Override public void onMessage(final int id, String text) {
                    log(name + " message " + text);
                    new Thread(new Runnable() {
                        @Override public void run() {
                            try { Thread.sleep(300); } catch (InterruptedException e) { return; }
                            me[0].reply(id, name.equals("Blue") ? 3 : 2);
                        }
                    }).start();
                }
                @Override public void onSetting(char key, int value) { log(name + " setting " + key + " " + value); }
            };
            me[0] = new StreamClient("fake-" + name, name, "127.0.0.1", source, listener);
            // flags: all abilities (127); white balance modes: all five (31)
            me[0].setCaps(new byte[] { 127, 31, 0, 0 });
            if (name.equals("Red")) me[0].setStatus(42, false, 2);
            else if (name.equals("Green")) me[0].setStatus(8, true, 1);
            me[0].start();
        }
        Thread.sleep(300000);
        System.exit(0);
    }
}
