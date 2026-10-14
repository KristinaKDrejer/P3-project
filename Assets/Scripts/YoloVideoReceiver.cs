using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;

[Serializable] public class Det { public int id; public string label; public float conf, cx, cy, w, h; }
[Serializable] public class DetFrame { public Det[] detections; }

public class YoloVideoReceiver : MonoBehaviour
{
    public int port = 5005;
    public RawImage display;

    UdpClient client;
    Thread thread;
    volatile bool running;
    byte[] latest;
    readonly object lockObj = new object();

    Texture2D tex;
    readonly List<RectTransform> boxes = new List<RectTransform>();

    void Start()
    {
        client = new UdpClient(port);
        client.Client.ReceiveBufferSize = 1 << 20;
        running = true;
        thread = new Thread(Listen) { IsBackground = true };
        thread.Start();
    }

    void Listen()
    {
        var ep = new IPEndPoint(IPAddress.Any, 0);
        while (running)
        {
            try
            {
                byte[] data = client.Receive(ref ep);
                lock (lockObj) latest = data;
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }
    }

    void Update()
    {
        byte[] data;
        lock (lockObj) { data = latest; latest = null; }
        if (data == null || data.Length < 4) return;

        int metaLen = BitConverter.ToInt32(data, 0);
        if (metaLen < 0 || 4 + metaLen > data.Length) return;

        string json = Encoding.UTF8.GetString(data, 4, metaLen);
        int jpgStart = 4 + metaLen;
        byte[] jpg = new byte[data.Length - jpgStart];
        Buffer.BlockCopy(data, jpgStart, jpg, 0, jpg.Length);

        if (tex == null)
        {
            tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            display.texture = tex;
        }
        tex.LoadImage(jpg);

      
    }

   
    void OnDestroy()
    {
        running = false;
        client?.Close();
    }
}