using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class PoseSequencer : MonoBehaviour
{
    public PoseMatcher matcher;         // its "Hold Seconds" is how long each pose must be held
    public Animator[] poses;            // pose models, in the order they should be shown
    public float delayBetweenPoses = 1.5f;   // pause on "matched" before switching

    [Header("Finish")]
    public int roundsRequired = 3;      // how many times the whole sequence must be completed
    public string sceneToLoad = "";     // scene name; must be added in File > Build Settings
    public float loadDelay = 2f;        // pause on the final message before loading

    [Header("UI (optional)")]
    public Text progressText;           // "Round 1 / 3 - Pose 2 / 5: ButterflyPose"
    public Text messageText;            // "Pose matched!" / "All done!"

    int index;
    int round;                          // 0-based
    float switchTimer;
    bool waiting;
    bool finished;
    float loadTimer;

    void Awake()
    {
        // Runs before any Start(), so the first model is active when PoseMatcher maps its bones
        for (int i = 0; i < poses.Length; i++)
            if (poses[i] != null) poses[i].gameObject.SetActive(i == 0);
    }

    void Start()
    {
        if (poses.Length == 0 || matcher == null)
        {
            Debug.LogWarning("PoseSequencer: assign the matcher and at least one pose.");
            enabled = false;
            return;
        }
        ShowPose(0);
    }

    void Update()
    {
        if (finished)
        {
            loadTimer -= Time.deltaTime;
            if (loadTimer <= 0f && !string.IsNullOrEmpty(sceneToLoad))
            {
                enabled = false;   // make sure we only load once
                SceneManager.LoadScene(sceneToLoad);
            }
            return;
        }

        if (!waiting)
        {
            if (matcher.matched)
            {
                waiting = true;
                switchTimer = delayBetweenPoses;
                if (messageText != null) messageText.text = "Pose matched!";
            }
            return;
        }

        switchTimer -= Time.deltaTime;
        if (switchTimer > 0f) return;

        int next = index + 1;
        if (next >= poses.Length)
        {
            round++;
            if (round >= roundsRequired)
            {
                finished = true;
                loadTimer = loadDelay;
                if (messageText != null) messageText.text = "All poses complete!";
                return;
            }
            next = 0;   // start the next round
        }
        ShowPose(next);
    }

    void ShowPose(int newIndex)
    {
        // Hide the old model, show the new one
        for (int i = 0; i < poses.Length; i++)
            if (poses[i] != null) poses[i].gameObject.SetActive(i == newIndex);

        index = newIndex;
        waiting = false;
        matcher.SetTarget(poses[index]);   // remaps the bones and resets the hold timer

        if (messageText != null) messageText.text = "";
        if (progressText != null)
            progressText.text = $"Round {round + 1} / {roundsRequired} - Pose {index + 1} / {poses.Length}: {poses[index].name}";
    }

    // Optional: hook this to a UI button to restart from the beginning
    public void Restart()
    {
        finished = false;
        enabled = true;
        round = 0;
        ShowPose(0);
    }
}