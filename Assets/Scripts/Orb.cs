using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

public enum OrbType { whimsy, discovery, imaginary, reality, creativity, recovery, monotony, toxicity }
public class Orb : MonoBehaviour
{
    [SerializeField]
    Sprite[] orbSprites;
    [SerializeField]
    private Color[] orbOutlineColors;

    [SerializeField]
    Image image;

    [SerializeField] private Image outline;

    [SerializeField]
    float lerpSpeed;

    public RectTransform rect;
    public OrbType orbType;
    private Vector3? targetLocalPos;
    public Tile currentTile;

    // Primed state
    private bool isPrimed = false;
    private Tweener punchTween;

    [SerializeField] private float punchScale = 0.15f;
    [SerializeField] private float punchDuration = 0.2f;

    private void Awake()
    {
        rect = GetComponent<RectTransform>();
    }

    public void Initialize(Vector2 spawnPos, float orbRadius, OrbType type, Tile currentTile)
    {
        orbType = type;
        image.sprite = orbSprites[(int) type];
        outline.sprite = orbSprites[(int) type];
        outline.color = orbOutlineColors[(int) type];
        rect.sizeDelta = new Vector2(orbRadius * 2, orbRadius * 2);
        rect.localPosition = spawnPos;
        this.currentTile = currentTile;
        isPrimed = false;
        if (outline) outline.enabled = false;
        if(currentTile != null )
        {
            targetLocalPos = currentTile.rect.localPosition;
        }

    }

    private void Update()
    {
        if (!targetLocalPos.HasValue) return;

        rect.localPosition = Vector3.Lerp(rect.localPosition, (Vector3)targetLocalPos, Time.deltaTime * lerpSpeed);
    }

    public void SetTargetLocalPos(Vector3? pos)
    {
        targetLocalPos = pos;
    }

    public void ResetTargetLocalPos()
    {
        targetLocalPos = currentTile.GetComponent<RectTransform>().localPosition;
    }

    /// <summary>
    /// Sets the primed state by enabling/disabling the outline.
    /// </summary>
    public void SetPrimed(bool primed, float scaleMultiplier = 1f)
    {
        if (isPrimed == primed) return;
        isPrimed = primed;

        if (outline) outline.enabled = primed;

        if (primed)
        {
            DoPunchScale();
        }
    }

    /// <summary>
    /// Called when primed state is refreshed (timer reset due to match change).
    /// </summary>
    public void RefreshPrimed()
    {
        if (isPrimed)
        {
            DoPunchScale();
        }
    }

    private void DoPunchScale()
    {
        // Kill any existing punch to avoid stacking
        punchTween?.Kill();
        rect.localScale = Vector3.one;
        punchTween = rect.DOPunchScale(Vector3.one * punchScale, punchDuration, 1, 0.5f);
    }

    /// <summary>
    /// Plays spawn animation when orb appears in place (no skyfall).
    /// </summary>
    public void PlaySpawnAnimation()
    {
        // Scale from 0 to 1 with overshoot
        rect.localScale = Vector3.zero;
        rect.DOScale(Vector3.one, 0.25f).SetEase(Ease.OutBack);

        // Fade in
        CanvasGroup cg = GetComponent<CanvasGroup>();
        if (cg != null)
        {
            cg.alpha = 0f;
            cg.DOFade(1f, 0.2f);
        }
    }
}
