using UnityEngine;
using UnityEngine.UI;

public class PoseMatcher : MonoBehaviour
{
    public YoloVideoReceiver receiver;
    public Animator targetModel;        // the 3D model (Humanoid rig) showing the pose
    public Camera viewCamera;           // the camera that looks at the model

    [Header("UI (all optional)")]
    public Text scoreText;
    public Image matchBar;              // Image with Type = Filled, shows how close the pose is
    public Text holdTimerText;          // counts up while the pose is being held
    public Text feedbackText;           // correction hints (give it room for 3 lines)

    [Header("Matching")]
    public float frameAspect = 640f / 480f;          // width / height of the webcam frame
    [Range(0.5f, 1f)] public float matchThreshold = 0.9f;   // 0.9 = 90% match before the hold timer starts
    public float holdSeconds = 1f;      // how long the user must hold the pose
    public bool flipX = false;          // tick if the model is seen from behind

    [Header("Feedback")]
    public float hintAngle = 20f;       // start coaching a limb once it is off by more than this (degrees)
    public float fixedAngle = 12f;      // a limb counts as fixed once it is within this (degrees)
    public float giveUpSeconds = 10f;   // skip a limb that has not improved for this long
    public float lostGrace = 1f;        // seconds a limb may be hidden before we drop it
    public float smoothTime = 0.35f;    // higher = steadier hints, slower to react
    public bool userPerspective = false; // tick if left/right hints feel reversed to the user

    public float score;                 // 1 = perfect match
    public bool matched;

    float heldFor;
    readonly Transform[] joint = new Transform[17];   // COCO keypoint order

    // Limbs to compare (COCO indices): shoulder->elbow, elbow->wrist, hip->knee, knee->ankle
    static readonly int[,] Bones = {
        {5,7},{7,9},{6,8},{8,10},{11,13},{13,15},{12,14},{14,16}
    };
    // Same order as Bones above
    static readonly string[] Sides = { "left", "left", "right", "right", "left", "left", "right", "right" };
    static readonly string[] LimbNames = { "upper arm", "forearm", "upper arm", "forearm", "thigh", "shin", "thigh", "shin" };
    static readonly string[] EndNames = { "elbow", "wrist", "elbow", "wrist", "knee", "ankle", "knee", "ankle" };

    // Smoothed per-limb state (index = row in Bones)
    const int N = 8;
    readonly Vector2[] smUser = new Vector2[N];     // where the user's limb points
    readonly Vector2[] smTarget = new Vector2[N];   // where the model's limb points
    readonly float[] smAngle = new float[N];        // degrees between the two
    readonly bool[] hasHistory = new bool[N];
    readonly float[] lastSeen = new float[N];
    readonly float[] skipUntil = new float[N];

    // Hint focus state
    int focus = -1;
    float focusStartAngle, bestAngle, lastProgressTime;
    float praiseUntil;
    string praiseText = "";

    void Start()
    {
        if (targetModel != null) SetTarget(targetModel);
    }

    void Map(int index, HumanBodyBones bone)
    {
        joint[index] = targetModel.GetBoneTransform(bone);
        if (joint[index] == null)
            Debug.LogWarning("Bone not found (is the rig set to Humanoid?): " + bone);
    }

    public void SetTarget(Animator model)
    {
        targetModel = model;

        Map(5, HumanBodyBones.LeftUpperArm); Map(7, HumanBodyBones.LeftLowerArm); Map(9, HumanBodyBones.LeftHand);
        Map(6, HumanBodyBones.RightUpperArm); Map(8, HumanBodyBones.RightLowerArm); Map(10, HumanBodyBones.RightHand);
        Map(11, HumanBodyBones.LeftUpperLeg); Map(13, HumanBodyBones.LeftLowerLeg); Map(15, HumanBodyBones.LeftFoot);
        Map(12, HumanBodyBones.RightUpperLeg); Map(14, HumanBodyBones.RightLowerLeg); Map(16, HumanBodyBones.RightFoot);

        heldFor = 0f;     // start the hold timer fresh for the new pose
        matched = false;
        ResetFeedback();
    }

    void ResetFeedback()
    {
        focus = -1;
        praiseUntil = 0f;
        for (int b = 0; b < N; b++) { hasHistory[b] = false; skipUntil[b] = 0f; }
    }

    void Update()
    {
        Det d = receiver != null ? receiver.latestPerson : null;
        if (d == null || d.kp == null || d.kp.Length < 51)
        {
            Report(0f, 0);
            UpdateHint(0);
            return;
        }

        // Forget limbs that have been hidden for too long
        for (int b = 0; b < N; b++)
            if (hasHistory[b] && Time.time - lastSeen[b] > lostGrace) hasHistory[b] = false;

        float alpha = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, smoothTime));
        float sum = 0f;
        int n = 0;

        for (int b = 0; b < Bones.GetLength(0); b++)
        {
            int a = Bones[b, 0], c = Bones[b, 1];
            if (joint[a] == null || joint[c] == null) continue;
            if (d.kp[a * 3 + 2] < receiver.keypointConfidence ||
                d.kp[c * 3 + 2] < receiver.keypointConfidence) continue;   // keypoint not confident

            // User's limb direction (x right, y up). Webcam y points down, so flip it.
            Vector2 u = new Vector2((d.kp[c * 3] - d.kp[a * 3]) * frameAspect,
                                    -(d.kp[c * 3 + 1] - d.kp[a * 3 + 1]));
            if (flipX) u.x = -u.x;

            // Model's limb direction, projected onto the camera's right/up plane
            Vector3 v = joint[c].position - joint[a].position;
            Vector2 m = new Vector2(Vector3.Dot(v, viewCamera.transform.right),
                                    Vector3.Dot(v, viewCamera.transform.up));

            if (u.sqrMagnitude < 1e-6f || m.sqrMagnitude < 1e-6f) continue;

            Vector2 un = u.normalized, mn = m.normalized;
            sum += Vector2.Dot(un, mn);   // cosine of the angle between the limbs
            n++;

            // Smooth this limb's directions over time so the hints do not jitter
            if (!hasHistory[b])
            {
                smUser[b] = un; smTarget[b] = mn; hasHistory[b] = true;
            }
            else
            {
                smUser[b] = Vector2.Lerp(smUser[b], un, alpha);
                smTarget[b] = Vector2.Lerp(smTarget[b], mn, alpha);
                if (smUser[b].sqrMagnitude < 1e-6f) smUser[b] = un;
                if (smTarget[b].sqrMagnitude < 1e-6f) smTarget[b] = mn;
                smUser[b].Normalize();
                smTarget[b].Normalize();
            }
            smAngle[b] = Vector2.Angle(smUser[b], smTarget[b]);
            lastSeen[b] = Time.time;
        }

        Report(n >= 4 ? sum / n : 0f, n);
        UpdateHint(n);
    }

    void Report(float s, int bonesUsed)
    {
        score = s;
        if (score >= matchThreshold) heldFor += Time.deltaTime; else heldFor = 0f;
        matched = heldFor >= holdSeconds;

        if (holdTimerText != null)
        {
            holdTimerText.text = heldFor > 0f
                ? $"Hold: {Mathf.Min(heldFor, holdSeconds):0.0} / {holdSeconds:0.0}s"
                : "";
        }

        if (matchBar != null)
        {
            matchBar.fillAmount = bonesUsed < 4 ? 0f : Mathf.Clamp01(score);
            matchBar.color = score >= matchThreshold ? Color.green : Color.yellow;
        }

        if (scoreText != null)
        {
            scoreText.text = bonesUsed < 4
                ? "Step into view"
                : $"Match: {Mathf.Clamp01(score) * 100f:0}%" + (matched ? "  - POSE MATCHED!" : "");
        }
    }

    // ---------------------------------------------------------------- feedback

    bool Visible(int b)
    {
        return hasHistory[b] && Time.time - lastSeen[b] <= lostGrace;
    }

    void UpdateHint(int bonesUsed)
    {
        if (feedbackText == null) return;

        if (bonesUsed < 4) { focus = -1; feedbackText.text = ""; return; }

        // Close enough overall: stop coaching and let them hold the pose
        if (score >= matchThreshold)
        {
            focus = -1;
            feedbackText.text = matched ? "" : "Hold it right there!";
            return;
        }

        // Keep working on the same limb until it improves, is fixed, or is lost
        if (focus >= 0)
        {
            if (!Visible(focus))
            {
                focus = -1;
            }
            else if (smAngle[focus] <= fixedAngle)
            {
                praiseText = $"Good - your {Sides[focus]} {LimbNames[focus]} is in place";
                praiseUntil = Time.time + 1.2f;
                focus = -1;
            }
            else
            {
                if (smAngle[focus] < bestAngle - 3f)
                {
                    bestAngle = smAngle[focus];
                    lastProgressTime = Time.time;
                }
                if (Time.time - lastProgressTime > giveUpSeconds)
                {
                    skipUntil[focus] = Time.time + 6f;   // try another limb for a while
                    focus = -1;
                }
            }
        }

        // Short pause to confirm a fixed limb before moving to the next one
        if (focus < 0 && Time.time < praiseUntil)
        {
            feedbackText.text = praiseText;
            return;
        }

        // Pick the worst limb (only when we are not already working on one)
        if (focus < 0)
        {
            int worst = -1;
            float worstAngle = 0f;
            for (int b = 0; b < N; b++)
            {
                if (!Visible(b) || Time.time < skipUntil[b]) continue;
                if (smAngle[b] > worstAngle) { worstAngle = smAngle[b]; worst = b; }
            }

            if (worst < 0 || worstAngle < hintAngle)
            {
                feedbackText.text = "Almost there - small tweaks";
                return;
            }

            focus = worst;
            focusStartAngle = bestAngle = smAngle[worst];
            lastProgressTime = Time.time;
        }

        feedbackText.text = Describe(focus);
    }

    string Describe(int b)
    {
        float ang = smAngle[b];
        string side = Sides[b];

        string howMuch = ang > 60f ? "a big adjustment" : ang > 35f ? "a medium adjustment" : "a small adjustment";

        string line1 = $"Move your {side} {EndNames[b]} {Dir8(smTarget[b] - smUser[b])}";
        string line2 = $"Your {side} {LimbNames[b]} should point {Dir8(smTarget[b])} (now {Dir8(smUser[b])}) - " +
                       $"{Mathf.RoundToInt(ang)}° off, {howMuch}";

        string line3 = "";
        if (smAngle[b] > bestAngle + 8f) line3 = "\nThat's moving away - try the other direction";
        else if (smAngle[b] < focusStartAngle - 8f) line3 = "\nGetting closer, keep going";

        return line1 + "\n" + line2 + line3;
    }

    // Turns a direction on screen (x right, y up) into words, 8 directions
    string Dir8(Vector2 v)
    {
        if (v.sqrMagnitude < 1e-6f) return "where it is";

        string R = userPerspective ? "left" : "right";
        string L = userPerspective ? "right" : "left";

        float a = Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg;   // 0 = right, 90 = up
        int sector = Mathf.RoundToInt(a / 45f);            // -4..4
        switch (sector)
        {
            case 0: return $"out to the {R}";
            case 1: return $"up and to the {R}";
            case 2: return "straight up";
            case 3: return $"up and to the {L}";
            case 4:
            case -4: return $"out to the {L}";
            case -3: return $"down and to the {L}";
            case -2: return "straight down";
            default: return $"down and to the {R}";   // -1
        }
    }
}