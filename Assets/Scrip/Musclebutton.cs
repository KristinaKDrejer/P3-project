using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(Button))]

public class Musclebutton : MonoBehaviour
{
    [SerializeField] Musclepopup popup;
    [SerializeField] string title;
    [SerializeField, TextArea(3, 6)] string description;
    // Start is called once before the first execution of Update after the MonoBehaviour is created

   void Awake()
    {
        GetComponent<Button>().onClick.AddListener(() => popup.show(title, description));
    }
}
