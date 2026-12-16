import cv2, json, socket, struct
from ultralytics import YOLO

model = YOLO("yolo26n-pose.pt")
sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
UNITY_ADDR = ("127.0.0.1", 5005)
MAX_PACKET = 65000

# COCO keypoint indices:
# 0 nose, 1 l_eye, 2 r_eye, 3 l_ear, 4 r_ear, 5 l_shoulder, 6 r_shoulder,
# 7 l_elbow, 8 r_elbow, 9 l_wrist, 10 r_wrist, 11 l_hip, 12 r_hip,
# 13 l_knee, 14 r_knee, 15 l_ankle, 16 r_ankle
# "left/right" = the person's own left/right. In the image, y grows downward.

def classify_pose(kp, kc):
    def ok(*idx):
        return all(kc[i] > 0.5 for i in idx)

    if ok(5, 6, 9, 10):
        shoulder_w = abs(kp[5][0] - kp[6][0])
        # T-pose: wrists level with shoulders and spread far apart
        level = abs(kp[9][1] - kp[5][1]) < 0.08 and abs(kp[10][1] - kp[6][1]) < 0.08
        wide = abs(kp[9][0] - kp[10][0]) > 2.5 * shoulder_w
        if level and wide:
            return "t_pose"

        # Hands up: wrist clearly above the shoulder
        l_up = kp[9][1] < kp[5][1] - 0.05
        r_up = kp[10][1] < kp[6][1] - 0.05
        if l_up and r_up:
            return "both_hands_up"
        if l_up:
            return "left_hand_up"
        if r_up:
            return "right_hand_up"
    return "standing"

cap = cv2.VideoCapture(0)
try:
    while True:
        ok, frame = cap.read()
        if not ok:
            break
        frame = cv2.resize(frame, (640, 480))

        res = model.track(frame, persist=True, conf=0.4, verbose=False)[0]

        people = []
        if res.keypoints is not None and res.boxes is not None and len(res.boxes) > 0:
            kpts = res.keypoints.xyn.tolist()      # [person][17][x, y] normalized
            kconf = res.keypoints.conf.tolist()    # [person][17]
            boxes = res.boxes.xyxyn.tolist()
            confs = res.boxes.conf.tolist()
            ids = res.boxes.id.int().tolist() if res.boxes.id is not None else list(range(len(boxes)))

            for (x1, y1, x2, y2), tid, bconf, kp, kc in zip(boxes, ids, confs, kpts, kconf):
                flat = []                          # x0,y0,c0,x1,y1,c1,... (51 numbers)
                for (x, y), c in zip(kp, kc):
                    flat += [round(x, 4), round(y, 4), round(c, 3)]
                people.append({
                    "id": tid, "label": "person", "conf": round(bconf, 3),
                    "cx": (x1 + x2) / 2, "cy": (y1 + y2) / 2,
                    "w": x2 - x1, "h": y2 - y1,
                    "pose": classify_pose(kp, kc),
                    "kp": flat,
                })
        meta = json.dumps({"detections": people}).encode("utf-8")

        quality = 70
        while True:
            _, jpg = cv2.imencode(".jpg", frame, [cv2.IMWRITE_JPEG_QUALITY, quality])
            if 4 + len(meta) + len(jpg) <= MAX_PACKET or quality <= 20:
                break
            quality -= 10

        packet = struct.pack("<I", len(meta)) + meta + jpg.tobytes()
        if len(packet) <= 65507:
            sock.sendto(packet, UNITY_ADDR)
except KeyboardInterrupt:
    pass
finally:
    cap.release()

