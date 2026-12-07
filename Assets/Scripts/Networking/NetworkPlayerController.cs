
using Unity.Netcode;
using UnityEngine;

public class NetworkPlayerController : NetworkBehaviour
{
    [SerializeField] private float moveSpeed = 5f;

    public override void OnNetworkSpawn()
    {
        // Give each player a separate starting position.
        if (IsOwner)
        {
            transform.position = new Vector3(
                (float)OwnerClientId * 2.5f,
                1f,
                0f
            );
        }
    }

    private void Update()
    {
        // Only the owning player can control this character.
        if (!IsOwner)
            return;

        float horizontal = Input.GetAxis("Horizontal");
        float vertical = Input.GetAxis("Vertical");

        Vector3 movement = new Vector3(
            horizontal,
            0f,
            vertical
        );

        transform.position +=
            movement * moveSpeed * Time.deltaTime;
    }
}
