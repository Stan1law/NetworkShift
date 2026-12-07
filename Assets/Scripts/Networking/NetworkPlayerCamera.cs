
using Unity.Netcode;
using UnityEngine;

public class NetworkPlayerCamera : NetworkBehaviour
{
    private Camera playerCamera;
    private AudioListener playerAudioListener;
    private MouseLook mouseLook;
    private Renderer[] playerRenderers;

    private void Awake()
    {
        playerCamera = GetComponentInChildren<Camera>(true);
        playerAudioListener = GetComponentInChildren<AudioListener>(true);
        mouseLook = GetComponentInChildren<MouseLook>(true);

        playerRenderers = GetComponentsInChildren<Renderer>(true);

        // All cameras start disabled.
        if (playerCamera != null)
            playerCamera.enabled = false;

        if (playerAudioListener != null)
            playerAudioListener.enabled = false;

        if (mouseLook != null)
            mouseLook.enabled = false;
    }

    public override void OnNetworkSpawn()
    {
        // Only the owning player gets a camera.
        bool isLocalPlayer = IsOwner;

        if (playerCamera != null)
        {
            playerCamera.enabled = isLocalPlayer;
            playerCamera.tag = isLocalPlayer
                ? "MainCamera"
                : "Untagged";
        }

        if (playerAudioListener != null)
            playerAudioListener.enabled = isLocalPlayer;

        if (mouseLook != null)
            mouseLook.enabled = isLocalPlayer;

        // Hide the temporary capsule body from its own first-person view.
        if (isLocalPlayer)
        {
            foreach (Renderer renderer in playerRenderers)
                renderer.enabled = false;

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    public override void OnNetworkDespawn()
    {
        if (IsOwner)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
