using UnityEngine;
using UnityEngine.UI;

public class PoseMatcher : MonoBehaviour
{
    public YoloVideoReceiver receiver;
    public Animator targetModel;        // the 3D model (Humanoid rig) showing the pose
    public Camera viewCamera;           // the camera that looks at the model
    public Text scoreText;              // optional on-screen text
    public Text timerText;
    public float frameAspect = 640f / 480f;          // width / height of the webcam frame
    [Range(0.5f, 1f)] public float matchThreshold = 0.9f;   // 0.9 = 90% match
    public float holdSeconds = 1f;      // how long the user must hold the pose
    public bool flipX = false;          // tick if the model is seen from behind
    public Image matchBar;   // Image with Type = Filled; fills as the pose is held
    public float score;                 // 1 = perfect match
    public bool matched;

    float heldFor;
    readonly Transform[] joint = new Transform[17];   // COCO keypoint order

    // Limbs to compare (COCO indices): shoulder->elbow, elbow->wrist, hip->knee, knee->ankle
    static readonly int[,] Bones = {
        {5,7},{7,9},{6,8},{8,10},{11,13},{13,15},{12,14},{14,16}
    };

    void Start()
    {
        Map(5, HumanBodyBones.LeftUpperArm); Map(7, HumanBodyBones.LeftLowerArm); Map(9, HumanBodyBones.LeftHand);
        Map(6, HumanBodyBones.RightUpperArm); Map(8, HumanBodyBones.RightLowerArm); Map(10, HumanBodyBones.RightHand);
        Map(11, HumanBodyBones.LeftUpperLeg); Map(13, HumanBodyBones.LeftLowerLeg); Map(15, HumanBodyBones.LeftFoot);
        Map(12, HumanBodyBones.RightUpperLeg); Map(14, HumanBodyBones.RightLowerLeg); Map(16, HumanBodyBones.RightFoot);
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
            return;
        }

        float sum = 0f;
        int n = 0;
        for (int b = 0; b < Bones.GetLength(0); b++)
        {
            int a = Bones[b, 0], c = Bones[b, 1];
            if (joint[a] == null || joint[c] == null) continue;
            if (d.kp[a * 3 + 2] < receiver.keypointConfidence ||
            d.kp[c * 3 + 2] < receiver.keypointConfidence) continue;   // keypoint not confident   // keypoint not confident

            // User's limb direction (x right, y up). Webcam y points down, so flip it.
            Vector2 u = new Vector2((d.kp[c * 3] - d.kp[a * 3]) * frameAspect,
                                    -(d.kp[c * 3 + 1] - d.kp[a * 3 + 1]));
            if (flipX) u.x = -u.x;

            // Model's limb direction, projected onto the camera's right/up plane
            Vector3 v = joint[c].position - joint[a].position;
            Vector2 m = new Vector2(Vector3.Dot(v, viewCamera.transform.right),
                                    Vector3.Dot(v, viewCamera.transform.up));

            if (u.sqrMagnitude < 1e-6f || m.sqrMagnitude < 1e-6f) continue;
            sum += Vector2.Dot(u.normalized, m.normalized);   // cosine of the angle between the limbs
            n++;
        }

        Report(n >= 4 ? sum / n : 0f, n);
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
}
