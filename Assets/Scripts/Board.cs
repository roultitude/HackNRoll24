using DG.Tweening;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using TMPro;
using UnityEngine;

// Represents a group of tiles that form a valid match and are counting down
public class PrimedMatch
{
    public HashSet<Tile> tiles;
    public HashSet<Orb> orbs; // Track actual orbs for proper unpriming
    public OrbType orbType;
    public float timeRemaining;
    public float totalTime;

    public PrimedMatch(HashSet<Tile> tiles, OrbType orbType, float primeTime)
    {
        this.tiles = new HashSet<Tile>(tiles);
        this.orbs = new HashSet<Orb>();
        // Capture the actual orbs at creation time
        foreach (Tile t in tiles)
        {
            if (t.currentOrb) orbs.Add(t.currentOrb);
        }
        this.orbType = orbType;
        this.timeRemaining = primeTime;
        this.totalTime = primeTime;
    }

    public bool MatchesExactly(HashSet<Tile> otherTiles, OrbType otherType)
    {
        if (orbType != otherType) return false;
        if (tiles.Count != otherTiles.Count) return false;
        return tiles.SetEquals(otherTiles);
    }

    public bool OverlapsWith(HashSet<Tile> otherTiles)
    {
        return tiles.Overlaps(otherTiles);
    }

    public void UnprimeOrbs(float scaleMultiplier)
    {
        foreach (Orb orb in orbs)
        {
            if (orb) orb.SetPrimed(false, scaleMultiplier);
        }
    }
}

public class Board : MonoBehaviour
{
    public static Board Instance;

    public Tile currentTile;

    public RectTransform rect;

    public RectTransform dummyRect;

    public int boardHeight, boardWidth;

    [SerializeField]
    Tile tilePrefab;

    [SerializeField]
    Orb orbPrefab;

    [SerializeField]
    TMPro.TextMeshProUGUI comboTextPrefab;

    [SerializeField]
    private Sprite[] tileSprites;

    [SerializeField]
    private AudioClip swapSound;

    private float pointMult;

    public float tileRadius;

    public Tile[,] tiles;

    // Simultaneous matching system
    private Queue<HashSet<Tile>> matchQueue = new Queue<HashSet<Tile>>();
    private bool isProcessingQueue = false;
    private HashSet<Tile> tilesBeingCleared = new HashSet<Tile>();
    public Tile heldOrbTile; // The tile where the held orb logically belongs (excluded from matching)

    // Audio cooldown to prevent swap sound spam
    private float lastSwapSoundTime = 0f;
    private const float SWAP_SOUND_COOLDOWN = 0.05f; // 50ms minimum between swap sounds

    // Primed match system
    private List<PrimedMatch> primedMatches = new List<PrimedMatch>();
    [Header("Primed Match Settings")]
    public float primeTime = 0.4f; // Time before match clears (configurable)
    public float primedScaleMultiplier = 1.2f; // How much orbs scale up when primed
    public bool cascadesUsePrimeTime = false; // Do cascade matches also wait?

    // Pending orb system (replaces skyfall)
    [Header("Pending Orb Settings")]
    public float pendingOrbDelay = 0.5f; // Time before pending orb becomes real
    [SerializeField] private GameObject pendingOrbVisualPrefab; // Optional visual placeholder
    private Dictionary<Tile, float> pendingOrbs = new Dictionary<Tile, float>();
    private Dictionary<Tile, GameObject> pendingVisuals = new Dictionary<Tile, GameObject>();

    // Clear animation settings
    [Header("Clear Animation Settings")]
    public float clearAnimationDuration = 0.25f;
    public AnimationCurve clearScaleCurve = AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);
    public AnimationCurve clearAlphaCurve = AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);

    private void Awake()
    {
        if (!Instance)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
        }
        rect = GetComponent<RectTransform>();
    }

    private void Start() //after init
    {
        Random.InitState(GameNetworkManager.Instance.rngSeed.Value);
        InitializeBoard();
        SpawnOrbs();
    }

    private void Update()
    {
        // Update primed matches every frame (to tick timers)
        if (primedMatches.Count > 0 && !isProcessingQueue)
        {
            UpdatePrimedMatches();
        }

        // Update pending orbs (tick timers and spawn when ready)
        UpdatePendingOrbs();
    }

    /// <summary>
    /// Updates pending orb timers and spawns real orbs when delay expires.
    /// </summary>
    private void UpdatePendingOrbs()
    {
        if (pendingOrbs.Count == 0) return;

        List<Tile> tilesToSpawn = new List<Tile>();
        List<Tile> keys = new List<Tile>(pendingOrbs.Keys);

        foreach (Tile tile in keys)
        {
            pendingOrbs[tile] -= Time.deltaTime;
            if (pendingOrbs[tile] <= 0)
            {
                tilesToSpawn.Add(tile);
            }
        }

        // Spawn real orbs for tiles whose delay has expired
        foreach (Tile tile in tilesToSpawn)
        {
            pendingOrbs.Remove(tile);
            SpawnOrbAtTile(tile);
        }

        // Check for cascades if any orbs were spawned
        if (tilesToSpawn.Count > 0)
        {
            if (cascadesUsePrimeTime)
            {
                UpdatePrimedMatches();
            }
            else
            {
                CheckAndQueueMatches();
            }
        }
    }

    private void InitializeBoard()
    {
        tiles = new Tile[boardHeight,boardWidth];
        int tileSpriteCounter = 0;
        tileRadius = 500/boardWidth;
        
        for (int i = 0; i < boardHeight; i++)
        {
            for (int j = 0; j < boardWidth; j++)
            {
                tiles[i, j] = Instantiate(tilePrefab, rect);
                tiles[i, j].InitializeTile(j,i,
                    BoardCoordToLocalPos(i,j),
                    tileRadius, 
                    tileSprites[tileSpriteCounter]);
                tileSpriteCounter = (tileSpriteCounter + 1) % tileSprites.Length;
            }
            if(boardWidth%2 == 0) tileSpriteCounter = (tileSpriteCounter + 1) % tileSprites.Length;
        }

    }

    public void SpawnOrbs()
    {
        for (int i = 0; i < boardHeight; i++)
        {
            for (int j = 0; j < boardWidth; j++)
            {
                OrbType type = GetNonMatchingOrbType(i, j);
                tiles[i, j].currentOrb = Instantiate(orbPrefab, rect);
                tiles[i, j].currentOrb.Initialize(BoardCoordToLocalPos(i, j), tileRadius - 2, type, tiles[i, j]);
            }
        }
    }

    /// <summary>
    /// Returns an orb type that won't create a match at the given position.
    /// Checks left and bottom neighbors since we spawn left-to-right, bottom-to-top.
    /// </summary>
    private OrbType GetNonMatchingOrbType(int row, int col)
    {
        List<OrbType> forbidden = new List<OrbType>();

        // Check horizontal: if two tiles to the left have the same type, forbid it
        if (col >= 2)
        {
            Orb left1 = tiles[row, col - 1].currentOrb;
            Orb left2 = tiles[row, col - 2].currentOrb;
            if (left1 != null && left2 != null && left1.orbType == left2.orbType)
            {
                forbidden.Add(left1.orbType);
            }
        }

        // Check vertical: if two tiles below have the same type, forbid it
        if (row >= 2)
        {
            Orb bot1 = tiles[row - 1, col].currentOrb;
            Orb bot2 = tiles[row - 2, col].currentOrb;
            if (bot1 != null && bot2 != null && bot1.orbType == bot2.orbType)
            {
                forbidden.Add(bot1.orbType);
            }
        }

        // Pick a random type that's not forbidden
        List<OrbType> allowed = new List<OrbType>();
        for (int i = 0; i < 6; i++)
        {
            OrbType t = (OrbType)i;
            if (!forbidden.Contains(t))
            {
                allowed.Add(t);
            }
        }

        return allowed[Random.Range(0, allowed.Count)];
    }

    public void SetCurrentTile(Tile tile)
    {
        if (currentTile == tile) return;
        if(tile != null) // try swap if currently holding
        {
            if (TouchControls.Instance.currentOrb)
            {
                // Update held orb's logical tile position before swap
                heldOrbTile = tile;
                Swap(TouchControls.Instance.currentOrb.currentTile, tile, true, true);
            }
        }
        currentTile = tile;

    }

    private void Swap(Tile from, Tile to, bool playAudio = false, bool checkMatches = false)
    {
        if(!GameManager.Instance.roundStarted)
        {
            GameManager.Instance.StartRound();
        }

        // Handle pending orbs during swap:
        // If swapping into a pending tile, transfer the pending state to the tile we're leaving
        bool fromHasPending = pendingOrbs.ContainsKey(from);
        bool toHasPending = pendingOrbs.ContainsKey(to);

        if (toHasPending && from.currentOrb != null && to.currentOrb == null)
        {
            // Swapping an orb INTO a pending tile - transfer pending to 'from'
            float remainingTime = pendingOrbs[to];
            CancelPendingOrb(to);
            pendingOrbs[from] = remainingTime;
            SpawnPendingVisual(from);
        }
        else if (fromHasPending && to.currentOrb != null && from.currentOrb == null)
        {
            // Swapping an orb INTO 'from' which is pending - transfer pending to 'to'
            float remainingTime = pendingOrbs[from];
            CancelPendingOrb(from);
            pendingOrbs[to] = remainingTime;
            SpawnPendingVisual(to);
        }
        else
        {
            // Normal case: cancel pending on any tile receiving an orb
            if (from.currentOrb != null)
                CancelPendingOrb(to);
            if (to.currentOrb != null)
                CancelPendingOrb(from);
        }

        Orb fromOrb = from.currentOrb;
        from.currentOrb = to.currentOrb;
        to.currentOrb = fromOrb;
        if (from.currentOrb)
        {
            from.currentOrb.SetTargetLocalPos(from.rect.localPosition);
            from.currentOrb.currentTile = from;
        }
        if (to.currentOrb)
        {
            to.currentOrb.SetTargetLocalPos(to.rect.localPosition);
            to.currentOrb.currentTile = to;
        }

        // Safety check: ensure no tile is left empty without a pending orb
        // This catches race conditions where we swap with a just-spawned orb
        if (from.currentOrb == null && !pendingOrbs.ContainsKey(from) && from != heldOrbTile)
        {
            pendingOrbs[from] = pendingOrbDelay;
            SpawnPendingVisual(from);
        }
        if (to.currentOrb == null && !pendingOrbs.ContainsKey(to) && to != heldOrbTile)
        {
            pendingOrbs[to] = pendingOrbDelay;
            SpawnPendingVisual(to);
        }

        if (playAudio && Time.time - lastSwapSoundTime >= SWAP_SOUND_COOLDOWN)
        {
            AudioManager.Instance.clipSource.PlayOneShot(swapSound);
            lastSwapSoundTime = Time.time;
        }

        // Trigger primed match checking after swap
        if (checkMatches)
        {
            UpdatePrimedMatches();
        }
    }

    /// <summary>
    /// Cancels a pending orb on a tile (if any) and cleans up its visual.
    /// </summary>
    private void CancelPendingOrb(Tile tile)
    {
        if (pendingOrbs.ContainsKey(tile))
        {
            pendingOrbs.Remove(tile);
        }
        if (pendingVisuals.TryGetValue(tile, out GameObject visual))
        {
            Destroy(visual);
            pendingVisuals.Remove(tile);
        }
    }

    public HashSet<Tile> CheckMatches(Tile checkingTile, bool isPrimary, Tile excludeTile = null)
    {
        HashSet<Tile> matchedOrbs = new HashSet<Tile>();

        // Skip if this tile is excluded, being cleared, or has no orb
        if (checkingTile == excludeTile || tilesBeingCleared.Contains(checkingTile) || !checkingTile.currentOrb)
            return matchedOrbs;

        OrbType activeOrbType = checkingTile.currentOrb.orbType;

        // Check horizontal line (left + right from checking tile)
        List<Tile> horizontal = new List<Tile> { checkingTile };
        // Check left
        Tile other = checkingTile.left;
        while (other && other != excludeTile && !tilesBeingCleared.Contains(other) &&
               other.currentOrb && other.currentOrb.orbType == activeOrbType)
        {
            horizontal.Add(other);
            other = other.left;
        }
        // Check right
        other = checkingTile.right;
        while (other && other != excludeTile && !tilesBeingCleared.Contains(other) &&
               other.currentOrb && other.currentOrb.orbType == activeOrbType)
        {
            horizontal.Add(other);
            other = other.right;
        }
        if (horizontal.Count >= 3)
        {
            foreach (Tile t in horizontal) matchedOrbs.Add(t);
        }

        // Check vertical line (top + bottom from checking tile)
        List<Tile> vertical = new List<Tile> { checkingTile };
        // Check down
        other = checkingTile.bot;
        while (other && other != excludeTile && !tilesBeingCleared.Contains(other) &&
               other.currentOrb && other.currentOrb.orbType == activeOrbType)
        {
            vertical.Add(other);
            other = other.bot;
        }
        // Check up
        other = checkingTile.top;
        while (other && other != excludeTile && !tilesBeingCleared.Contains(other) &&
               other.currentOrb && other.currentOrb.orbType == activeOrbType)
        {
            vertical.Add(other);
            other = other.top;
        }
        if (vertical.Count >= 3)
        {
            foreach (Tile t in vertical) matchedOrbs.Add(t);
        }

        return matchedOrbs;
    }

    /// <summary>
    /// Finds all distinct match groups on the board.
    /// Each group is a connected set of tiles of the same orb type that form a valid match.
    /// </summary>
    private List<(HashSet<Tile> tiles, OrbType orbType)> FindAllMatchGroups(Tile excludeTile = null)
    {
        List<(HashSet<Tile> tiles, OrbType orbType)> groups = new List<(HashSet<Tile>, OrbType)>();

        // First, collect all individual line matches (horizontal and vertical)
        List<(HashSet<Tile> tiles, OrbType orbType)> lineMatches = new List<(HashSet<Tile>, OrbType)>();

        for (int i = 0; i < boardHeight; i++)
        {
            for (int j = 0; j < boardWidth; j++)
            {
                Tile tile = tiles[i, j];
                if (tile == excludeTile) continue;
                if (tilesBeingCleared.Contains(tile) || !tile.currentOrb) continue;

                OrbType orbType = tile.currentOrb.orbType;

                // Check horizontal match starting from this tile (only if leftmost or at edge)
                if (tile.left == null || tile.left == excludeTile ||
                    tilesBeingCleared.Contains(tile.left) || !tile.left.currentOrb ||
                    tile.left.currentOrb.orbType != orbType)
                {
                    // This could be the start of a horizontal line
                    List<Tile> horizontal = new List<Tile> { tile };
                    Tile other = tile.right;
                    while (other && other != excludeTile && !tilesBeingCleared.Contains(other) &&
                           other.currentOrb && other.currentOrb.orbType == orbType)
                    {
                        horizontal.Add(other);
                        other = other.right;
                    }
                    if (horizontal.Count >= 3)
                    {
                        lineMatches.Add((new HashSet<Tile>(horizontal), orbType));
                    }
                }

                // Check vertical match starting from this tile (only if bottommost or at edge)
                if (tile.bot == null || tile.bot == excludeTile ||
                    tilesBeingCleared.Contains(tile.bot) || !tile.bot.currentOrb ||
                    tile.bot.currentOrb.orbType != orbType)
                {
                    // This could be the start of a vertical line
                    List<Tile> vertical = new List<Tile> { tile };
                    Tile other = tile.top;
                    while (other && other != excludeTile && !tilesBeingCleared.Contains(other) &&
                           other.currentOrb && other.currentOrb.orbType == orbType)
                    {
                        vertical.Add(other);
                        other = other.top;
                    }
                    if (vertical.Count >= 3)
                    {
                        lineMatches.Add((new HashSet<Tile>(vertical), orbType));
                    }
                }
            }
        }

        // Merge overlapping line matches of the same orb type into groups
        // This correctly handles L-shapes, T-shapes, crosses, etc.
        HashSet<int> merged = new HashSet<int>();
        for (int i = 0; i < lineMatches.Count; i++)
        {
            if (merged.Contains(i)) continue;

            HashSet<Tile> group = new HashSet<Tile>(lineMatches[i].tiles);
            OrbType groupType = lineMatches[i].orbType;
            merged.Add(i);

            // Keep merging until no more overlaps found
            bool foundOverlap;
            do
            {
                foundOverlap = false;
                for (int j = 0; j < lineMatches.Count; j++)
                {
                    if (merged.Contains(j)) continue;
                    if (lineMatches[j].orbType != groupType) continue;

                    // Check if this line overlaps with current group
                    if (lineMatches[j].tiles.Overlaps(group))
                    {
                        group.UnionWith(lineMatches[j].tiles);
                        merged.Add(j);
                        foundOverlap = true;
                    }
                }
            } while (foundOverlap);

            groups.Add((group, groupType));
        }

        return groups;
    }

    /// <summary>
    /// Updates the primed match system. Called every frame or after swaps.
    /// </summary>
    private void UpdatePrimedMatches()
    {
        // Find all current valid match groups
        var currentGroups = FindAllMatchGroups(heldOrbTile);

        // Track which primed matches are still valid
        List<PrimedMatch> toRemove = new List<PrimedMatch>();
        HashSet<int> matchedGroupIndices = new HashSet<int>();

        // Check each existing primed match
        foreach (var primed in primedMatches)
        {
            bool foundExactMatch = false;

            for (int i = 0; i < currentGroups.Count; i++)
            {
                if (matchedGroupIndices.Contains(i)) continue;

                var (groupTiles, groupType) = currentGroups[i];

                if (primed.MatchesExactly(groupTiles, groupType))
                {
                    // Exact match - keep counting down
                    foundExactMatch = true;
                    matchedGroupIndices.Add(i);
                    break;
                }
            }

            if (!foundExactMatch)
            {
                // Match changed or no longer valid - remove it
                // Unprime the actual orbs (not tile.currentOrb which may have changed)
                primed.UnprimeOrbs(primedScaleMultiplier);
                toRemove.Add(primed);
            }
        }

        // Remove invalid primed matches
        foreach (var primed in toRemove)
        {
            primedMatches.Remove(primed);
        }

        // Add new primed matches for groups that weren't matched
        for (int i = 0; i < currentGroups.Count; i++)
        {
            if (matchedGroupIndices.Contains(i)) continue;

            var (groupTiles, groupType) = currentGroups[i];

            // Check if this overlaps with any existing primed match (means it changed)
            bool overlapsExisting = primedMatches.Any(p => p.OverlapsWith(groupTiles));

            if (overlapsExisting)
            {
                // Find and reset the overlapping primed match
                foreach (var primed in primedMatches.ToList())
                {
                    if (primed.OverlapsWith(groupTiles))
                    {
                        // Unprime the actual orbs
                        primed.UnprimeOrbs(primedScaleMultiplier);
                        primedMatches.Remove(primed);
                    }
                }
            }

            // Create new primed match
            PrimedMatch newPrimed = new PrimedMatch(groupTiles, groupType, primeTime);
            primedMatches.Add(newPrimed);

            // Prime the orbs visually (or refresh if already primed)
            foreach (Tile t in groupTiles)
            {
                if (t.currentOrb)
                {
                    if (overlapsExisting)
                    {
                        // Match changed - refresh the punch effect
                        t.currentOrb.RefreshPrimed();
                    }
                    t.currentOrb.SetPrimed(true, primedScaleMultiplier);
                }
            }
        }

        // Update timers and check for expired matches
        List<PrimedMatch> expired = new List<PrimedMatch>();
        foreach (var primed in primedMatches)
        {
            primed.timeRemaining -= Time.deltaTime;
            if (primed.timeRemaining <= 0)
            {
                expired.Add(primed);
            }
        }

        // Process expired matches
        if (expired.Count > 0)
        {
            HashSet<Tile> allExpiredTiles = new HashSet<Tile>();
            foreach (var primed in expired)
            {
                allExpiredTiles.UnionWith(primed.tiles);
                primedMatches.Remove(primed);
            }

            // Clear the expired matches
            if (allExpiredTiles.Count > 0)
            {
                // Mark as being cleared
                tilesBeingCleared.UnionWith(allExpiredTiles);
                StartCoroutine(ClearTilesSimultaneous(allExpiredTiles));
            }
        }
    }

    /// <summary>
    /// Called after swap to update primed matches.
    /// </summary>
    public void OnSwapPerformed()
    {
        UpdatePrimedMatches();
    }

    /// <summary>
    /// Scans the board for matches (excluding held orb) and queues them for processing.
    /// Called after each swap during dragging.
    /// </summary>
    public void CheckAndQueueMatches()
    {
        HashSet<Tile> allMatched = new HashSet<Tile>();

        for (int i = 0; i < boardHeight; i++)
        {
            for (int j = 0; j < boardWidth; j++)
            {
                Tile tile = tiles[i, j];
                // Skip tiles that are being cleared or have no orb
                if (tilesBeingCleared.Contains(tile) || !tile.currentOrb) continue;
                // Skip the held orb's tile
                if (tile == heldOrbTile) continue;

                HashSet<Tile> matches = CheckMatches(tile, true, heldOrbTile);
                if (matches.Count >= 3)
                {
                    allMatched.UnionWith(matches);
                }
            }
        }

        if (allMatched.Count >= 3)
        {
            matchQueue.Enqueue(allMatched);

            // Start processing if not already running
            if (!isProcessingQueue)
            {
                StartCoroutine(ProcessMatchQueue());
            }
        }
    }

    /// <summary>
    /// Background coroutine that processes queued matches while player continues dragging.
    /// </summary>
    private IEnumerator ProcessMatchQueue()
    {
        isProcessingQueue = true;

        // Initialize point multiplier if this is a fresh drag session
        if (pointMult < 1f) pointMult = 1f;

        while (true)
        {
            // Process all queued matches
            while (matchQueue.Count > 0)
            {
                // DISCARD the queued set - it may be stale due to gravity/fill
                // Instead, do a fresh scan for current matches
                matchQueue.Clear();

                HashSet<Tile> freshMatches = new HashSet<Tile>();
                for (int i = 0; i < boardHeight; i++)
                {
                    for (int j = 0; j < boardWidth; j++)
                    {
                        Tile tile = tiles[i, j];
                        if (tilesBeingCleared.Contains(tile) || !tile.currentOrb) continue;
                        if (tile == heldOrbTile) continue;

                        HashSet<Tile> matches = CheckMatches(tile, true, heldOrbTile);
                        if (matches.Count >= 3)
                        {
                            freshMatches.UnionWith(matches);
                        }
                    }
                }

                if (freshMatches.Count >= 3)
                {
                    // Mark tiles as being cleared
                    tilesBeingCleared.UnionWith(freshMatches);

                    // Clear tiles and wait for completion
                    yield return StartCoroutine(ClearTilesSimultaneous(freshMatches));
                }
                else
                {
                    // No valid matches found, exit inner loop
                    break;
                }
            }

            // Wait a frame for any new matches from swaps
            yield return null;

            // If still nothing queued and nothing being cleared, we're done
            if (matchQueue.Count == 0 && tilesBeingCleared.Count == 0)
            {
                break;
            }
        }

        isProcessingQueue = false;
    }

    /// <summary>
    /// Clears tiles without blocking - used during simultaneous matching.
    /// </summary>
    private IEnumerator ClearTilesSimultaneous(HashSet<Tile> tilesToClear)
    {
        pointMult *= 1.05f;

        // Capture the actual orbs to clear NOW, before any swaps can change them
        // Map orb -> tile position for combo text spawning
        Dictionary<Orb, Vector3> orbsToDestroy = new Dictionary<Orb, Vector3>();
        foreach (Tile tile in tilesToClear)
        {
            if (tile == heldOrbTile) continue;
            if (!tile.currentOrb) continue;
            orbsToDestroy[tile.currentOrb] = tile.rect.position;
            // Detach orb from tile immediately so swaps don't affect it
            tile.currentOrb = null;
        }

        // Animate clear using animation curves
        float elapsed = 0f;
        while (elapsed < clearAnimationDuration)
        {
            float t = elapsed / clearAnimationDuration;
            float scale = clearScaleCurve.Evaluate(t);
            float alpha = clearAlphaCurve.Evaluate(t);

            foreach (Orb orb in orbsToDestroy.Keys)
            {
                if (!orb) continue;
                orb.rect.localScale = Vector3.one * scale;
                orb.GetComponent<CanvasGroup>().alpha = alpha;
            }

            elapsed += Time.deltaTime;
            yield return null;
        }

        // Destroy orbs and spawn combo text
        foreach (var kvp in orbsToDestroy)
        {
            Orb orb = kvp.Key;
            Vector3 position = kvp.Value;

            if (!orb) continue;

            GameManager.Instance.AddPoints(pointMult);
            TextMeshProUGUI text = Instantiate(comboTextPrefab, position, Quaternion.identity, dummyRect);
            text.text = pointMult.ToString("0.0") + "x";
            text.rectTransform.localScale = Vector3.one * Mathf.Sqrt(pointMult);
            text.rectTransform.DOScale(1, 1f).SetEase(Ease.InOutQuad).OnComplete(() => Destroy(text.gameObject));

            Destroy(orb.gameObject);
        }

        // Remove all cleared tiles from being-cleared set AFTER destroying orbs
        foreach (Tile tile in tilesToClear)
        {
            tilesBeingCleared.Remove(tile);
        }

        AudioManager.Instance.PlayMatch();

        // Mark cleared tiles as pending orbs (replaces gravity/skyfall)
        foreach (Tile tile in tilesToClear)
        {
            if (tile == heldOrbTile) continue;
            if (!pendingOrbs.ContainsKey(tile))
            {
                pendingOrbs[tile] = pendingOrbDelay;
                SpawnPendingVisual(tile);
            }
        }
        // Cascade check happens in UpdatePendingOrbs when orbs spawn
    }

    /// <summary>
    /// Called when player releases the orb - finalizes any pending matches.
    /// </summary>
    public IEnumerator FinalizeMatches()
    {
        heldOrbTile = null; // No longer excluding any tile

        // Do one final primed match check (now including the dropped orb)
        UpdatePrimedMatches();

        // Wait for all primed matches, pending orbs, and clears to resolve
        while (primedMatches.Count > 0 || isProcessingQueue || tilesBeingCleared.Count > 0 || pendingOrbs.Count > 0)
        {
            // Keep updating primed matches to tick their timers
            if (primedMatches.Count > 0 && !isProcessingQueue)
            {
                UpdatePrimedMatches();
            }
            // Pending orbs are updated in Update() automatically
            yield return null;
        }

        // Reset multiplier for next drag
        pointMult = 1f;
        AudioManager.Instance.ResetPitch();

        GameManager.Instance.EndRound();
    }

    /// <summary>
    /// Resets the simultaneous matching state - call when starting a new drag.
    /// </summary>
    public void StartDragSession()
    {
        if (!GameManager.Instance.roundStarted)
        {
            GameManager.Instance.StartRound();
        }
        pointMult = 1f;
        AudioManager.Instance.ResetPitch();

        // Clear any existing primed matches (shouldn't be any, but just in case)
        foreach (var primed in primedMatches)
        {
            primed.UnprimeOrbs(primedScaleMultiplier);
        }
        primedMatches.Clear();
    }

    public IEnumerator ResolveBoard()
    {
        AudioManager.Instance.ResetPitch();
        TouchControls.Instance.isControlsActive = false;
        pointMult = 1;

        // Find all initial matches
        HashSet<Tile> allMatches = new HashSet<Tile>();
        for (int i = 0; i < boardHeight; i++)
        {
            for (int j = 0; j < boardWidth; j++)
            {
                HashSet<Tile> matches = CheckMatches(tiles[i, j], true);
                allMatches.UnionWith(matches);
            }
        }

        while (allMatches.Count > 0)
        {
            yield return ClearTiles(allMatches);

            // Mark cleared tiles as pending orbs (replaces gravity/skyfall)
            foreach (Tile tile in allMatches)
            {
                if (!pendingOrbs.ContainsKey(tile))
                {
                    pendingOrbs[tile] = pendingOrbDelay;
                    SpawnPendingVisual(tile);
                }
            }

            // Wait for pending orbs to spawn
            while (pendingOrbs.Count > 0)
            {
                yield return null;
            }

            yield return new WaitForSeconds(0.2f);

            // Check for new matches
            allMatches.Clear();
            for (int i = 0; i < boardHeight; i++)
            {
                for (int j = 0; j < boardWidth; j++)
                {
                    HashSet<Tile> matches = CheckMatches(tiles[i, j], true);
                    allMatches.UnionWith(matches);
                }
            }
        }

        TouchControls.Instance.isControlsActive = true;
        GameManager.Instance.EndRound();
        yield return null;
    }
    /// <summary>
    /// Spawns a visual placeholder at a tile to indicate a pending orb.
    /// </summary>
    private void SpawnPendingVisual(Tile tile)
    {
        if (pendingOrbVisualPrefab == null) return;

        GameObject visual = Instantiate(pendingOrbVisualPrefab, rect);
        RectTransform visualRect = visual.GetComponent<RectTransform>();
        if (visualRect != null)
        {
            visualRect.localPosition = tile.rect.localPosition;
            visualRect.sizeDelta = new Vector2((tileRadius - 2) * 2, (tileRadius - 2) * 2);
        }
        pendingVisuals[tile] = visual;
    }

    /// <summary>
    /// Spawns a real orb at the specified tile (in place, no falling).
    /// </summary>
    private void SpawnOrbAtTile(Tile tile)
    {
        // Clean up pending visual if exists
        if (pendingVisuals.TryGetValue(tile, out GameObject visual))
        {
            Destroy(visual);
            pendingVisuals.Remove(tile);
        }

        // Don't spawn if tile already has an orb
        if (tile.currentOrb != null) return;

        // Don't spawn on the held orb's tile
        if (tile == heldOrbTile) return;

        // Spawn orb directly at tile position (no falling)
        tile.currentOrb = Instantiate(orbPrefab, rect);
        tile.currentOrb.Initialize(
            tile.rect.localPosition,  // Spawn AT tile position, not above
            tileRadius - 2,
            (OrbType)Random.Range(0, 6),
            tile
        );

        // Play spawn animation
        tile.currentOrb.PlaySpawnAnimation();
    }

    IEnumerator ClearTiles(HashSet<Tile> tilesToClear)
    {
        pointMult *= 1.05f;

        // Animate clear using animation curves
        float elapsed = 0f;
        while (elapsed < clearAnimationDuration)
        {
            float t = elapsed / clearAnimationDuration;
            float scale = clearScaleCurve.Evaluate(t);
            float alpha = clearAlphaCurve.Evaluate(t);

            foreach (Tile tile in tilesToClear)
            {
                if (!tile.currentOrb) continue;
                tile.currentOrb.rect.localScale = Vector3.one * scale;
                tile.currentOrb.GetComponent<CanvasGroup>().alpha = alpha;
            }

            elapsed += Time.deltaTime;
            yield return null;
        }

        foreach (Tile tile in tilesToClear)
        {
            if (!tile.currentOrb) continue;
            GameManager.Instance.AddPoints(pointMult);
            TextMeshProUGUI text = Instantiate(comboTextPrefab, tile.rect.position, Quaternion.identity, dummyRect);
            text.text = pointMult.ToString("0.0") + "x";
            text.rectTransform.localScale = Vector3.one * Mathf.Sqrt(pointMult);
            text.rectTransform.DOScale(1, 1f).SetEase(Ease.InOutQuad).OnComplete(()=> Destroy(text.gameObject));
            Destroy(tile.currentOrb.gameObject);
            tile.currentOrb = null;
        }
        AudioManager.Instance.PlayMatch();
    }
    private Tile IntToTileDir(int dir, Tile tile)
    {
        switch (dir)
        {
            case 0: return tile.left;
            case 1: return tile.top;
            case 2: return tile.right;
            case 3: return tile.bot;
            default:
                return null;
        }
    }
    private Vector2 BoardCoordToLocalPos(int i, int j)
    {
        return new Vector2((1-boardWidth)* tileRadius + j * 2 * tileRadius, (1 - boardHeight) * tileRadius + tileRadius * 2 * i);
    }
}
