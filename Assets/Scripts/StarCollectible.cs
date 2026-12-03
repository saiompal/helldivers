using UnityEngine;

public class StarCollectible : MonoBehaviour
{
    [Header("Effects")]
    public GameObject particleEffectPrefab; // Assign particle system prefab in Inspector


    private void OnTriggerEnter2D(Collider2D other)
    {
        if (!other.CompareTag("Player"))
        {
            return;
        }

        if (GameManager.Instance != null && GameManager.Instance.TryCollectStar())
        {
            SpriteRenderer appearance = GetComponent<SpriteRenderer>();
            if (appearance != null)
            {
                StarPickupEffect.Play(
                    transform.position, appearance.sprite, appearance.sharedMaterial);
            }

            // Instantiate the particle effect
            if (particleEffectPrefab != null)
            {
                Instantiate(particleEffectPrefab, transform.position, Quaternion.identity);
            }

            Destroy(gameObject);
        }
    }
}
