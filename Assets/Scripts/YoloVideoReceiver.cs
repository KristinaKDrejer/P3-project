using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;

[Serializable]
public class Det
{
    public int id; public string label, pose; public float conf, cx, cy, w, h;
    public float[] kp;   // 17 keypoints as x,y,confidence triples
}
[Serializable] public class DetFrame { public Det[] detections; }

public class YoloVideoReceiver : MonoBehaviour
{
    public int port = 5005;
    public RawImage display;
    public string currentPose = "none"; 
    public Det latestPerson;   // first detected person, read by PoseMatcher
    [Range(0f, 1f)] public float keypointConfidence = 0.5f;
    UdpClient client;
    Thread thread;
    volatile bool running;
    byte[] latest;
    readonly object lockObj = new object();

    Texture2D tex;

    class PersonViz
    {
        public GameObject root;
        public RectTransform[] dots = new RectTransform[17];
        public RectTransform[] lines;
        public Text label;
    }
    readonly List<PersonViz> people = new List<PersonViz>();

    static readonly int[,] Bones = {
        {5,7},{7,9},{6,8},{8,10},{5,6},{5,11},{6,12},{11,12},
        {11,13},{13,15},{12,14},{14,16},{0,5},{0,6}
    };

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

        display.uvRect = new Rect(1, 0, -1, 1);
        // Draw the skeletons and read the pose
        var frame = JsonUtility.FromJson<DetFrame>(json);
        DrawPeople(frame);
        bool any = frame.detections != null && frame.detections.Length > 0;
        currentPose = any ? frame.detections[0].pose : "none";
        latestPerson = any ? frame.detections[0] : null;
    }

    void DrawPeople(DetFrame frame)
    {
        Det[] dets = frame.detections ?? new Det[0];
        Rect area = display.rectTransform.rect;
        float W = area.width, H = area.height;

        for (int i = 0; i < dets.Length; i++)
        {
            if (i >= people.Count) people.Add(CreatePerson());
            PersonViz p = people[i];
            Det d = dets[i];
            p.root.SetActive(true);

            bool hasKp = d.kp != null && d.kp.Length >= 51;
            var pts = new Vector2[17];
            var vis = new bool[17];

            for (int k = 0; k < 17; k++)
            {
                if (hasKp)
                {
                    float x = d.kp[k * 3], y = d.kp[k * 3 + 1], c = d.kp[k * 3 + 2];
                    vis[k] = c > keypointConfidence && (x > 0f || y > 0f);
                    pts[k] = new Vector2((1 - x) * W, -y * H);   // y flipped: image is top-down
                }
                p.dots[k].gameObject.SetActive(vis[k]);
                p.dots[k].anchoredPosition = pts[k];
            }

            for (int b = 0; b < Bones.GetLength(0); b++)
            {
                int a = Bones[b, 0], c = Bones[b, 1];
                bool show = vis[a] && vis[c];
                p.lines[b].gameObject.SetActive(show);
                if (show)
                {
                    Vector2 dir = pts[c] - pts[a];
                    p.lines[b].anchoredPosition = pts[a];
                    p.lines[b].sizeDelta = new Vector2(dir.magnitude, 3f);
                    p.lines[b].localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
                }
            }

            // Label above the person's bounding box
            var lrt = p.label.rectTransform;
            lrt.anchoredPosition = new Vector2((1f - d.cx - d.w / 2f) * W, -(d.cy - d.h / 2f) * H);
            p.label.text = $"#{d.id}  {d.pose}";
        }
        for (int i = dets.Length; i < people.Count; i++)
            people[i].root.SetActive(false);
    }

    RectTransform MakeImage(Transform parent, string name, Color color, Vector2 size, Vector2 pivot)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0, 1);   // top-left, same origin as YOLO
        rt.pivot = pivot;
        rt.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return rt;
    }

    PersonViz CreatePerson()
    {
        var p = new PersonViz();
        var rootGO = new GameObject("Person", typeof(RectTransform));
        rootGO.transform.SetParent(display.rectTransform, false);
        var rootRT = rootGO.GetComponent<RectTransform>();
        rootRT.anchorMin = rootRT.anchorMax = new Vector2(0, 1);
        rootRT.sizeDelta = Vector2.zero;
        p.root = rootGO;

        p.lines = new RectTransform[Bones.GetLength(0)];
        for (int b = 0; b < p.lines.Length; b++)
            p.lines[b] = MakeImage(rootGO.transform, "Bone", Color.green, new Vector2(10, 3), new Vector2(0, 0.5f));
        for (int k = 0; k < 17; k++)
            p.dots[k] = MakeImage(rootGO.transform, "Joint", Color.yellow, new Vector2(8, 8), new Vector2(0.5f, 0.5f));

        var labelGO = new GameObject("Label", typeof(RectTransform), typeof(Text));
        labelGO.transform.SetParent(rootGO.transform, false);
        p.label = labelGO.GetComponent<Text>();
        p.label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        p.label.fontSize = 16;
        p.label.color = Color.cyan;
        p.label.alignment = TextAnchor.LowerLeft;
        p.label.raycastTarget = false;
        var lrt = p.label.rectTransform;
        lrt.anchorMin = lrt.anchorMax = new Vector2(0, 1);
        lrt.pivot = new Vector2(0, 0);
        lrt.sizeDelta = new Vector2(220, 24);
        return p;
    }

    void OnDestroy()
    {
        running = false;
        client?.Close();
    }
}