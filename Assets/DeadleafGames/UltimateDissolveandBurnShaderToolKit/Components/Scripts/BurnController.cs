using UnityEngine;
using System;
using System.Collections;

namespace DissolveBurnShaderToolkit.Controller
{
public class BurnController : MonoBehaviour
{
    [Header("Shader")]
    public Renderer targetRenderer;
    public string burnProperty = "_BurnAmount";

    [Header("Burn Settings")]
    public float burnDuration = 3f;

    [Header("Testing")]
    public bool triggerBurn;

    [Header("Particles")]
    public ParticleSystem burnParticles;

    [Tooltip("Delay before particles begin playing")]
    public float particleStartDelay = 0.25f;

    [Range(0f, 1f)]
    [Tooltip("When particles stop emitting (0.9 = 90% through burn)")]
    public float particleStopAt = 0.9f;

    [Header("Particle Movement")]
    public GameObject burnEndPoint;

    [Header("Deactivate")]
    public bool deactivateOnBurnComplete;
    public bool deactivateAfterParticlesFinish;

    [Header("Events")]
    public string burnCompleteEvent = "BurnFinished";

    public event Action<string> OnBurnFinished;

    private Material materialInstance;
    private bool isBurning;


    private void Awake()
    {
        if (targetRenderer == null)
        {
            Debug.LogError($"{name}: No Target Renderer assigned.");
            enabled = false;
            return;
        }

        materialInstance = targetRenderer.material;
        materialInstance.SetFloat(burnProperty, 0f);

        if (burnParticles != null)
        {
            var main = burnParticles.main;
            main.duration = burnDuration;
        }
    }


    private void Update()
    {
        if (triggerBurn)
        {
            triggerBurn = false;
            StartBurn();
        }
    }


    [ContextMenu("Start Burn")]
    public void StartBurn()
    {
        if (isBurning)
            return;

        StartCoroutine(BurnRoutine());
    }


    private IEnumerator BurnRoutine()
    {
        isBurning = true;

        bool particlesStarted = false;
        bool particlesStopped = false;

        float elapsed = 0f;

        Vector3 particleStartPos = Vector3.zero;

        if (burnParticles != null)
        {
            particleStartPos = burnParticles.transform.position;
        }


        while (elapsed < burnDuration)
        {
            elapsed += Time.deltaTime;

            float burnAmount = Mathf.Clamp01(elapsed / burnDuration);

            materialInstance.SetFloat(burnProperty, burnAmount);


            if (burnParticles != null && burnEndPoint != null)
            {
                burnParticles.transform.position = Vector3.Lerp(
                    particleStartPos,
                    burnEndPoint.transform.position,
                    burnAmount
                );
            }


            if (!particlesStarted &&
                burnParticles != null &&
                elapsed >= particleStartDelay)
            {
                burnParticles.Play();
                particlesStarted = true;
            }


            if (!particlesStopped &&
                burnParticles != null &&
                burnAmount >= particleStopAt)
            {
                burnParticles.Stop(
                    true,
                    ParticleSystemStopBehavior.StopEmitting
                );

                particlesStopped = true;
            }


            yield return null;
        }


        // Complete shader
        materialInstance.SetFloat(burnProperty, 1.5f);


        if (burnParticles != null && burnEndPoint != null)
        {
            burnParticles.transform.position =
                burnEndPoint.transform.position;
        }


        // Wait for particles to fully disappear
        if (deactivateAfterParticlesFinish)
        {
            if (burnParticles != null)
            {
                while (burnParticles.IsAlive(true))
                {
                    yield return null;
                }
            }
        }


        // Fire event before deactivation
        OnBurnFinished?.Invoke(burnCompleteEvent);


        // Deactivate
        if (deactivateOnBurnComplete || deactivateAfterParticlesFinish)
        {
            gameObject.SetActive(false);
        }


        isBurning = false;
    }


    [ContextMenu("Reset Burn")]
    public void ResetBurn()
    {
        StopAllCoroutines();

        isBurning = false;
        triggerBurn = false;

        if (materialInstance != null)
        {
            materialInstance.SetFloat(burnProperty, 0f);
        }

        if (burnParticles != null)
        {
            burnParticles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear
            );
        }

        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }
    }
}
}