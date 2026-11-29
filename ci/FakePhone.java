import com.multicam.camera.StreamClient;

import java.awt.Color;
import java.awt.Graphics2D;
import java.awt.image.BufferedImage;
import java.io.ByteArrayOutputStream;
import javax.imageio.ImageIO;

/** Three imitation phones that use the app's real network code. Used by the build's self test. */
public class FakePhone {
    public static void main(String[] args) throws Exception {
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
            StreamClient.Listener listener = new StreamClient.Listener() {
                @Override public void onSearching() { }
                @Override public void onConnected(String laptop) { System.out.println(name + " connected"); }
                @Override public void onLive(boolean live) { }
                @Override public void onCommand(char command) { }
            };
            new StreamClient("fake-" + name, name, "127.0.0.1", source, listener).start();
        }
        Thread.sleep(180000);
        System.exit(0);
    }
}
