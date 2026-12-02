using UnityEngine;

namespace DissolveBurnShaderToolkit.VFX
{
public class SetParticleMesh : MonoBehaviour
{
    [SerializeField] private ParticleSystem particleSystemTarget;
    [SerializeField] private GameObject sourceObject;

    private void Start()
    {
        SetMeshFromObject(sourceObject);
    }

    public void SetMeshFromObject(GameObject obj)
    {
        if (particleSystemTarget == null || obj == null)
            return;

        MeshFilter meshFilter = obj.GetComponent<MeshFilter>();

        if (meshFilter == null || meshFilter.sharedMesh == null)
        {
            Debug.LogWarning("No MeshFilter or Mesh found on source object.");
            return;
        }

        ParticleSystemRenderer psRenderer =
            particleSystemTarget.GetComponent<ParticleSystemRenderer>();

        psRenderer.renderMode = ParticleSystemRenderMode.Mesh;
        psRenderer.mesh = meshFilter.sharedMesh;
    }
}
}