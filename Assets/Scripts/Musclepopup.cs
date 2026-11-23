using UnityEngine;
using TMPro;

public class Musclepopup : MonoBehaviour
{
    [SerializeField] GameObject blocker;
    [SerializeField] GameObject panel;
    [SerializeField] TMP_Text titleText;
    [SerializeField] TMP_Text bodyText;

    public void show (string title, string body)
    {
      titleText.text = title;
      bodyText.text = body;
      blocker.SetActive(true);
      panel.SetActive(true);
    }

    public void Hide()
    {
        panel.SetActive(false);
        blocker.SetActive(false);
    }
        
    }


