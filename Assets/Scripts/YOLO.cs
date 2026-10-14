using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

[Serializable] public class Det { public int id; public string label; public float conf, cx, cy, w, h; }
[Serializable] public class DetFrame { public Det[] detections; }

public class YOLO : MonoBehaviour
{
    public int port = 5005;
    public Transform target;
    public float depth = 5f;   // distance from camera for the target

    UdpClient client;
    Thread thread;
    volatile bool running;
    string latest;
    readonly object lockObj = new object();

    void Start()
    {
        client = new UdpClient(port);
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
                lock (lockObj) latest = Encoding.UTF8.GetString(data);
            }
            catch (SocketException) { /* socket closed on shutdown */ }
        }
    }

    void Update()
    {
        string json;
        lock (lockObj) { json = latest; latest = null; }
        if (json == null) return;

        var frame = JsonUtility.FromJson<DetFrame>(json);
        if (frame.detections == null || frame.detections.Length == 0) return;

        Det d = frame.detections[0];
        // YOLO y is top-down, Unity viewport y is bottom-up
        Vector3 pos = Camera.main.ViewportToWorldPoint(new Vector3(d.cx, 1f - d.cy, depth));
        if (target != null) target.position = pos;
    }

    void OnDestroy()
    {
        running = false;
        client?.Close();
    }
}