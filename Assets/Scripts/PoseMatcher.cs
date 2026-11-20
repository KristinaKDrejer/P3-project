using UnityEngine;
using UnityEngine.UI;

public class PoseMatcher : MonoBehaviour
{
    public YoloVideoReceiver receiver;
    public Animator targetModel;        // the 3D model (Humanoid rig) showing the pose
    public Camera viewCamera;           // the camera that looks at the model
    public Text scoreText;              // optional on-screen text
    public Image matchBar;              // optional: Image with Type = Filled, shows how close the pose is
    public Text feedbackText;           // optional: shows the correction hint

    public float frameAspect = 640f / 480f;          // width / height of the webcam frame
    [Range(0.5f, 1f)] public float matchThreshold = 0.9f;   // 0.9 = 90% match before the hold timer starts
    public float holdSeconds = 1f;      // how long the user must hold the pose
    public float hintAngle = 20f;       // only give a hint if the worst limb is off by more than this (degrees)
    public bool flipX = false;          // tick if the model is seen from behind

    public float score;                 // 1 = perfect match
    public bool matched;

    float heldFor;
    readonly Transform[] joint = new Transform[17];   // COCO keypoint order

    // Limbs to compare (COCO indices): shoulder->elbow, elbow->wrist, hip->knee, knee->ankle
    static readonly int[,] Bones = {
        {5,7},{7,9},{6,8},{8,10},{11,13},{13,15},{12,14},{14,16}
    };

    // Same order as Bones above
    static readonly string[] BoneNames = {
        "left upper arm", "left forearm", "right upper arm", "right forearm",
        "left thigh", "left shin", "right thigh", "right shin"
    };

    void Start()
    {
        if (targetModel != null) SetTarget(targetModel);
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
    }

    void Map(int index, HumanBodyBones bone)
    {
        joint[index] = targetModel.GetBoneTransform(bone);
        if (joint[index] == null)
            Debug.LogWarning("Bone not found (is the rig set to Humanoid?): " + bone);
    }

    void Update()
    {
        Det d = receiver != null ? receiver.latestPerson : null;
        if (d == null || d.kp == null || d.kp.Length < 51)
        {
            Report(0f, 0);
            UpdateHint(0, -1, 0f, Vector2.zero);
            return;
        }

        float sum = 0f;
        int n = 0;

        // Track the limb that is furthest from the target pose
        float worstAngle = 0f;
        int worstBone = -1;
        Vector2 worstFix = Vector2.zero;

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

            float angle = Vector2.Angle(un, mn);
            if (angle > worstAngle)
            {
                worstAngle = angle;
                worstBone = b;
                worstFix = mn - un;   // direction the limb's end needs to move (x right, y up, on screen)
            }
            n++;
        }

        Report(n >= 4 ? sum / n : 0f, n);
        UpdateHint(n, worstBone, worstAngle, worstFix);
    }

    void Report(float s, int bonesUsed)
    {
        score = s;
        if (score >= matchThreshold) heldFor += Time.deltaTime; else heldFor = 0f;
        matched = heldFor >= holdSeconds;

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

    void UpdateHint(int bonesUsed, int worstBone, float worstAngle, Vector2 fix)
    {
        if (feedbackText == null) return;

        if (bonesUsed < 4) { feedbackText.text = ""; return; }
        if (worstBone < 0 || worstAngle < hintAngle)
        {
            feedbackText.text = matched ? "" : "Looking good, hold it!";
            return;
        }

        string dir;
        if (Mathf.Abs(fix.y) > Mathf.Abs(fix.x))
            dir = fix.y > 0 ? "up" : "down";
        else
            dir = fix.x > 0 ? "right" : "left";

        feedbackText.text = $"Move your {BoneNames[worstBone]} {dir}";
    }
}