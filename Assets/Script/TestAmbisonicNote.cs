using ImmersiveAudio.Osc;
using UnityEngine;

public class TestAmbisonicNote : MonoBehaviour
{

    private void Start()
    {
        SendNoteOnToREAPER();
    }

    [SerializeField]
    private AmbisonicNote note;

    public void SendNoteWithPositionToREAPER()
    {
        if (note.SendNoteWithPosition())
        {
            Debug.Log("Sent note with position to REAPER successfully.");
        }
        else
        {
            Debug.LogError("Failed to send note with position to REAPER.");
        }
    }

    public void SendNoteOnToREAPER()
    {
        if (note.SendNoteOn())
        {
            Debug.Log("Sent note on to REAPER successfully.");
        }
        else
        {
            Debug.LogError("Failed to send note on to REAPER.");
        }
    }

    public void SendNoteOffToREAPER()
    {
        note.SendNoteOff();
    }

}
