package com.multicam.camera;

import java.io.BufferedOutputStream;
import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.nio.charset.Charset;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.ThreadFactory;

/**
 * Finds the laptop and sends pictures to it. Plain Java, so the build can test it on a PC.
 * The protocol is described in windows/Server.cs.
 */
public class StreamClient {
    public static final int STREAM_PORT = 47800;
    public static final int DISCOVERY_PORT = 47801;
    private static final int MAX_UNANSWERED = 2;   // keeps the delay short on slow Wi-Fi
    private static final long LIVE_GAP_MS = 40;
    private static final long PREVIEW_GAP_MS = 160;
    private static final Charset UTF8 = Charset.forName("UTF-8");

    public static class Frame {
        public byte[] jpeg;
        public int length;
        public int quarterTurns;
    }

    public interface Source {
        /** Returns the next picture, waiting briefly, or null if none is ready. */
        Frame next(boolean live) throws InterruptedException;
    }

    public interface Listener {
        void onSearching();
        void onConnected(String laptop);
        void onLive(boolean live);
        void onCommand(char command);
        /** The laptop sent a message for the cameraman. The client has already said "delivered". */
        void onMessage(int id, String text);
        /** The laptop changed a setting: E brightness, W white balance, X/Y/F locks, J light, U cameraman locked out (1), Q take a photo. */
        void onSetting(char key, int value);
    }

    private final String id;
    private final String name;
    private final String manualHost;
    private final Source source;
    private final Listener listener;
    private final Object lock = new Object();
    private final Object outLock = new Object();
    private volatile DataOutputStream output;
    private volatile byte[] caps;
    private volatile byte[] status;
    private volatile boolean running;
    private volatile boolean live;
    private volatile Socket socket;
    private volatile DatagramSocket discovery;
    private Thread thread;
    private int unanswered;
    // Android forbids network writes on the screen thread, so replies and caps go through this one.
    private final ExecutorService writer = Executors.newSingleThreadExecutor(new ThreadFactory() {
        @Override public Thread newThread(Runnable r) {
            Thread t = new Thread(r, "stream-writer");
            t.setDaemon(true);
            return t;
        }
    });

    public StreamClient(String id, String name, String manualHost, Source source, Listener listener) {
        this.id = id;
        this.name = name;
        this.manualHost = manualHost == null ? "" : manualHost.trim();
        this.source = source;
        this.listener = listener;
    }

    public void start() {
        running = true;
        thread = new Thread(new Runnable() {
            @Override public void run() { loop(); }
        }, "stream");
        thread.start();
    }

    public void stop() {
        running = false;
        closeQuietly();
        DatagramSocket d = discovery;
        if (d != null) d.close();
        if (thread != null) thread.interrupt();
        writer.shutdown();
    }

    /** What this phone's camera can do: flags, white balance modes, 0, 0. */
    public void setCaps(byte[] value) {
        caps = value;
        sendCaps();
    }

    /** Battery and Wi-Fi: percent (255 unknown), 1 if charging, Wi-Fi bars 0 to 4 (255 unknown). Sent to the laptop now and on every connect. */
    public void setStatus(int battery, boolean charging, int wifiBars) {
        status = new byte[] { (byte) battery, (byte) (charging ? 1 : 0), (byte) wifiBars };
        sendStatus();
    }

    private void sendStatus() {
        runWrite(new Runnable() {
            @Override public void run() {
                byte[] value = status;
                DataOutputStream o = output;
                if (value == null || o == null) return;
                try {
                    synchronized (outLock) {
                        o.writeByte('D');
                        o.write(value, 0, 3);
                        o.flush();
                    }
                } catch (IOException e) {
                    closeQuietly();
                }
            }
        });
    }

    private void sendCaps() {
        runWrite(new Runnable() {
            @Override public void run() {
                byte[] c = caps;
                DataOutputStream o = output;
                if (c == null || o == null) return;
                try {
                    synchronized (outLock) {
                        o.writeByte('I');
                        o.write(c, 0, 4);
                        o.flush();
                    }
                } catch (IOException e) {
                    closeQuietly();
                }
            }
        });
    }

    private void runWrite(Runnable job) {
        try {
            writer.execute(job);
        } catch (RuntimeException ignored) { }
    }

    /** Tells the laptop what the cameraman did with a message: 2 OK, 3 can't. */
    public void reply(final int id, final int status) {
        runWrite(new Runnable() {
            @Override public void run() {
                DataOutputStream o = output;
                if (o == null) return;
                try {
                    synchronized (outLock) {
                        o.writeByte('K');
                        o.writeInt(id);
                        o.writeByte(status);
                        o.flush();
                    }
                } catch (IOException e) {
                    closeQuietly();
                }
            }
        });
    }

    private void closeQuietly() {
        Socket s = socket;
        if (s != null) {
            try { s.close(); } catch (IOException ignored) { }
        }
    }

    private void loop() {
        while (running) {
            try {
                listener.onSearching();
                String host = manualHost.length() > 0 ? manualHost : discover();
                if (host != null && running) session(host);
            } catch (InterruptedException e) {
                return;
            } catch (Exception ignored) {
                // laptop not reachable or the link dropped: try again
            } finally {
                output = null;
                closeQuietly();
                live = false;
            }
            if (running) {
                listener.onLive(false);
                try { Thread.sleep(1000); } catch (InterruptedException e) { return; }
            }
        }
    }

    /** Waits for the announcement the laptop sends every second. */
    private String discover() throws IOException {
        DatagramSocket d = new DatagramSocket(null);
        try {
            discovery = d;
            d.setReuseAddress(true);
            d.bind(new InetSocketAddress(DISCOVERY_PORT));
            d.setSoTimeout(2500);
            byte[] data = new byte[256];
            DatagramPacket packet = new DatagramPacket(data, data.length);
            d.receive(packet);
            String text = new String(data, 0, packet.getLength(), UTF8);
            return text.startsWith("MCAM1|") ? packet.getAddress().getHostAddress() : null;
        } catch (SocketTimeoutException e) {
            return null;
        } finally {
            d.close();
        }
    }

    private void session(String host) throws IOException, InterruptedException {
        final Socket s = new Socket();
        socket = s;
        if (!running) return;
        s.connect(new InetSocketAddress(host, STREAM_PORT), 3000);
        s.setTcpNoDelay(true);
        s.setSoTimeout(8000);
        DataOutputStream out = new DataOutputStream(new BufferedOutputStream(s.getOutputStream(), 65536));
        out.writeBytes("MCAM");
        out.writeByte(3);
        writeText(out, id);
        writeText(out, name);
        out.flush();

        synchronized (lock) { unanswered = 0; }
        output = out;
        final InputStream in = s.getInputStream();
        Thread reader = new Thread(new Runnable() {
            @Override public void run() { read(s, in); }
        }, "stream-read");
        reader.start();
        listener.onConnected(host);
        sendCaps();
        sendStatus();

        long lastPicture = 0;
        long lastWrite = System.currentTimeMillis();
        while (running && !s.isClosed()) {
            boolean ready;
            synchronized (lock) {
                if (unanswered >= MAX_UNANSWERED) lock.wait(200);
                ready = unanswered < MAX_UNANSWERED;
            }
            Frame frame = null;
            if (ready) {
                long gap = (live ? LIVE_GAP_MS : PREVIEW_GAP_MS) - (System.currentTimeMillis() - lastPicture);
                if (gap > 0) Thread.sleep(Math.min(gap, 20));
                else frame = source.next(live);
            }
            long now = System.currentTimeMillis();
            if (frame != null) {
                lastPicture = now;
                synchronized (lock) { unanswered++; }
                synchronized (outLock) {
                    out.writeByte('F');
                    out.writeByte(frame.quarterTurns);
                    out.writeInt(frame.length);
                    out.write(frame.jpeg, 0, frame.length);
                    out.flush();
                }
                lastWrite = now;
            } else if (now - lastWrite > 1000) {
                synchronized (outLock) {
                    out.writeByte('H');
                    out.flush();
                }
                lastWrite = now;
            }
        }
    }

    private void read(Socket s, InputStream stream) {
        try {
            DataInputStream in = new DataInputStream(stream);
            int b;
            while ((b = in.read()) >= 0) {
                if (b == 'A') {
                    synchronized (lock) {
                        if (unanswered > 0) unanswered--;
                        lock.notifyAll();
                    }
                } else if (b == 'L' || b == 'P') {
                    live = b == 'L';
                    listener.onLive(live);
                } else if (b == 'S' || b == '+' || b == '-') {
                    listener.onCommand((char) b);
                } else if (b == 'T') {
                    int id = in.readInt();
                    int length = in.readUnsignedShort();
                    if (length > 1000) throw new IOException("message too long");
                    byte[] text = new byte[length];
                    in.readFully(text);
                    reply(id, 1);
                    listener.onMessage(id, new String(text, UTF8));
                } else if (b == 'C') {
                    int key = in.readUnsignedByte();
                    int value = in.readShort();
                    listener.onSetting((char) key, value);
                }
            }
        } catch (IOException ignored) {
            // handled by closing below
        } finally {
            try { s.close(); } catch (IOException ignored) { }
        }
    }

    private static void writeText(DataOutputStream out, String text) throws IOException {
        String t = text.length() > 40 ? text.substring(0, 40) : text;
        byte[] bytes = t.getBytes(UTF8);
        out.writeByte(bytes.length);
        out.write(bytes);
    }
}
