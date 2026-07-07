using System.Collections;
using System.Collections.Generic;
using Oculus.Interaction;
using Oculus.Interaction.HandGrab;
using Oculus.Interaction.Samples;
using UnityEngine;

[DisallowMultipleComponent]
public class ChessPuzzleSequence : MonoBehaviour
{
    [Header("Scene References")]
    [SerializeField] private TrialProtocolRunner protocolRunner;
    [SerializeField] private Transform boardAnchor;
    [SerializeField] private Transform movablePieceTemplate;
    [SerializeField] private Transform secondaryMovablePieceTemplate;

    [Header("Imported Chess Prefabs")]
    [SerializeField] private GameObject whitePawnPrefab;
    [SerializeField] private GameObject blackPawnPrefab;
    [SerializeField] private GameObject whiteRookPrefab;
    [SerializeField] private GameObject blackRookPrefab;
    [SerializeField] private GameObject whiteQueenPrefab;
    [SerializeField] private GameObject blackQueenPrefab;
    [SerializeField] private GameObject whiteKingPrefab;
    [SerializeField] private GameObject blackKingPrefab;

    [Header("Puzzle Layout")]
    [SerializeField, Min(0.025f)] private float squareSizeMeters = 0.052f;
    [SerializeField, Min(0.01f)] private float pieceLiftMeters = 0.041f;
    [SerializeField] private Vector3 boardCenterOffset = Vector3.zero;
    [SerializeField] private Vector3 pieceVisualLocalOffset = new Vector3(0f, -0.0105f, 0f);
    [SerializeField] private Vector3 pieceVisualLocalEuler = new Vector3(0f, 0f, 0f);
    [SerializeField] private Vector3 pieceVisualLocalScale = Vector3.one;
    [SerializeField] private Vector3 pawnBoundsLocalPosition = new Vector3(0f, 0.027f, 0f);
    [SerializeField] private Vector3 pawnBoundsLocalScale = new Vector3(0.046f, 0.062f, 0.046f);
    [SerializeField, Range(0.2f, 0.95f)] private float importedPieceFootprintRatio = 0.58f;
    [SerializeField, Min(0f)] private float importedPieceBoardClearanceMeters = 0.0015f;

    [Header("Phase Timing")]
    [SerializeField] private string chessPhaseName = "ChessPuzzle";
    [SerializeField] private bool startPuzzleImmediately = true;
    [SerializeField] private bool unlockBothPlayerPiecesImmediately = true;
    [SerializeField, Min(0f)] private float openingThinkSeconds = 5.0f;
    [SerializeField, Min(0f)] private float responseThinkSeconds = 5.5f;
    [SerializeField, Min(0.05f)] private float responseMoveSeconds = 1.1f;

    [Header("Move Markers")]
    [SerializeField] private Color activeMarkerColor = new Color(0.26f, 0.82f, 0.52f, 1f);
    [SerializeField] private Color solvedMarkerColor = new Color(0.96f, 0.88f, 0.34f, 1f);

    private const int FileA = 0;
    private const int FileB = 1;
    private const int FileC = 2;
    private const int FileD = 3;
    private const int Rank1 = 0;
    private const int Rank2 = 1;
    private const int Rank3 = 2;
    private const int Rank4 = 3;

    private MiniChessSnapPiece _firstPawn;
    private MiniChessSnapPiece _secondPawn;
    private Renderer _firstMarkerRenderer;
    private Renderer _secondMarkerRenderer;
    private Transform _firstTarget;
    private Transform _secondTarget;
    private Transform _blackKing;
    private Transform _blackQueen;
    private Transform _blackC3Pawn;
    private bool _phaseRoutineStarted;
    private bool _firstMoveSolved;
    private bool _secondMoveSolved;
    private readonly List<GameObject> _generatedObjects = new List<GameObject>();
    private readonly Transform[,] _tileTargets = new Transform[4, 4];
    private readonly List<Transform> _snapTiles = new List<Transform>(16);

    private void Awake()
    {
        if (protocolRunner == null)
        {
            protocolRunner = FindObjectOfType<TrialProtocolRunner>();
        }

        if (boardAnchor == null)
        {
            GameObject board = GameObject.Find("ChessBoardPuzzle");
            if (board != null)
            {
                boardAnchor = board.transform;
            }
        }

        if (movablePieceTemplate == null)
        {
            GameObject piece = GameObject.Find("ChessPiece");
            if (piece != null)
            {
                movablePieceTemplate = piece.transform;
            }
        }

        if (secondaryMovablePieceTemplate == null)
        {
            GameObject piece = GameObject.Find("ChessPieceSecondary");
            if (piece != null)
            {
                secondaryMovablePieceTemplate = piece.transform;
            }
        }

        HideLegacyPlaceholders();
        BuildPuzzleVisuals();
    }

    private void Start()
    {
        if (startPuzzleImmediately)
        {
            BeginPuzzleSequence();
        }
    }

    private void Update()
    {
        if (startPuzzleImmediately)
        {
            return;
        }

        if (_phaseRoutineStarted || protocolRunner == null)
        {
            return;
        }

        if (protocolRunner.CurrentPhaseName != chessPhaseName)
        {
            return;
        }

        BeginPuzzleSequence();
    }

    private void BeginPuzzleSequence()
    {
        if (_phaseRoutineStarted)
        {
            return;
        }

        _phaseRoutineStarted = true;
        StartCoroutine(RunChessPhase());
    }

    private IEnumerator RunChessPhase()
    {
        if (_firstPawn != null)
        {
            _firstPawn.SetInteractable(true);
        }

        if (_secondPawn != null)
        {
            _secondPawn.SetInteractable(unlockBothPlayerPiecesImmediately);
        }

        if (!startPuzzleImmediately)
        {
            if (_firstPawn != null)
            {
                _firstPawn.SetInteractable(false);
            }

            yield return new WaitForSeconds(openingThinkSeconds);

            if (_firstPawn != null)
            {
                _firstPawn.SetInteractable(true);
            }
        }

        while (!_firstMoveSolved)
        {
            yield return null;
        }

        DestroyCapturedPiece(ref _blackQueen);

        yield return new WaitForSeconds(responseThinkSeconds);

        if (_blackKing != null)
        {
            yield return MovePieceToSquare(
                _blackKing,
                SquareWorldPosition(FileB, Rank4, importedPieceBoardClearanceMeters),
                responseMoveSeconds);
        }

        if (_secondPawn != null)
        {
            _secondPawn.SetInteractable(true);
        }

        while (!_secondMoveSolved)
        {
            yield return null;
        }

        DestroyCapturedPiece(ref _blackC3Pawn);

        if (_secondMarkerRenderer != null)
        {
            ApplyMarkerColor(_secondMarkerRenderer, solvedMarkerColor);
        }
    }

    private void BuildPuzzleVisuals()
    {
        if (boardAnchor == null || movablePieceTemplate == null)
        {
            return;
        }

        Transform existingGenerated = transform.Find("GeneratedMiniChess");
        if (existingGenerated != null)
        {
            Destroy(existingGenerated.gameObject);
        }

        GameObject generatedRoot = new GameObject("GeneratedMiniChess");
        generatedRoot.transform.SetParent(transform, false);
        _generatedObjects.Add(generatedRoot);
        _snapTiles.Clear();
        CreateAllSnapTiles(generatedRoot.transform);

        CreateStaticPiece("BlackRook_A4", blackRookPrefab, FileA, Rank4, generatedRoot.transform);
        _blackKing = CreateStaticPiece("BlackKing_C4", blackKingPrefab, FileC, Rank4, generatedRoot.transform);
        CreateStaticPiece("BlackRook_D4", blackRookPrefab, FileD, Rank4, generatedRoot.transform);
        CreateStaticPiece("BlackPawn_A3", blackPawnPrefab, FileA, Rank3, generatedRoot.transform);
        _blackQueen = CreateStaticPiece("BlackQueen_B3", blackQueenPrefab, FileB, Rank3, generatedRoot.transform);
        _blackC3Pawn = CreateStaticPiece("BlackPawn_C3", blackPawnPrefab, FileC, Rank3, generatedRoot.transform);
        CreateStaticPiece("BlackPawn_D3", blackPawnPrefab, FileD, Rank3, generatedRoot.transform);

        CreateStaticPiece("WhiteRook_A1", whiteRookPrefab, FileA, Rank1, generatedRoot.transform);
        CreateStaticPiece("WhiteQueen_B1", whiteQueenPrefab, FileB, Rank1, generatedRoot.transform);
        CreateStaticPiece("WhiteKing_C1", whiteKingPrefab, FileC, Rank1, generatedRoot.transform);
        CreateStaticPiece("WhiteRook_D1", whiteRookPrefab, FileD, Rank1, generatedRoot.transform);
        CreateStaticPiece("WhitePawn_D2", whitePawnPrefab, FileD, Rank2, generatedRoot.transform);

        _firstTarget = _tileTargets[FileB, Rank3];
        _firstMarkerRenderer = _firstTarget != null ? _firstTarget.GetComponent<Renderer>() : null;
        _secondTarget = _tileTargets[FileC, Rank3];
        _secondMarkerRenderer = _secondTarget != null ? _secondTarget.GetComponent<Renderer>() : null;

        Transform[] snapTiles = _snapTiles.ToArray();
        _firstPawn = PrepareMovablePawn(
            movablePieceTemplate,
            "WhitePawn_C2",
            FileC,
            Rank2,
            _firstTarget,
            _firstMarkerRenderer,
            snapTiles);

        Transform secondaryRoot = secondaryMovablePieceTemplate;
        if (secondaryRoot == null && movablePieceTemplate != null)
        {
            secondaryRoot = Instantiate(movablePieceTemplate.gameObject, movablePieceTemplate.parent).transform;
        }

        _secondPawn = PrepareMovablePawn(secondaryRoot,
            "WhitePawn_B2",
            FileB,
            Rank2,
            _secondTarget,
            _secondMarkerRenderer,
            snapTiles);

        if (_firstPawn != null)
        {
            _firstPawn.Snapped += _ => _firstMoveSolved = true;
        }

        if (_secondPawn != null)
        {
            _secondPawn.Snapped += _ => _secondMoveSolved = true;
        }
    }

    private MiniChessSnapPiece PrepareMovablePawn(
        Transform pieceRoot,
        string pieceName,
        int file,
        int rank,
        Transform target,
        Renderer markerRenderer,
        Transform[] snapTiles)
    {
        pieceRoot.name = pieceName;
        pieceRoot.position = SquareWorldPosition(file, rank, importedPieceBoardClearanceMeters);
        pieceRoot.rotation = Quaternion.identity;

        Rigidbody rb = pieceRoot.GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.useGravity = false;
            rb.isKinematic = false;
            rb.velocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.constraints = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezeRotation;
        }

        EnsureMetaHandGrabPipeline(pieceRoot, rb);

        RespawnOnDrop respawn = pieceRoot.GetComponent<RespawnOnDrop>();
        if (respawn != null)
        {
            respawn.enabled = false;
        }

        Transform labels = pieceRoot.Find("LabelPositions");
        if (labels != null)
        {
            labels.gameObject.SetActive(false);
        }

        Transform visuals = pieceRoot.Find("Visuals");
        if (visuals != null)
        {
            Transform knight = visuals.Find("Knight");
            if (knight != null)
            {
                knight.gameObject.SetActive(false);
            }

            Transform previousImported = visuals.Find("ImportedPawnVisual");
            if (previousImported != null)
            {
                Destroy(previousImported.gameObject);
            }

            if (whitePawnPrefab != null)
            {
                GameObject pawnVisual = Instantiate(whitePawnPrefab, visuals);
                pawnVisual.name = "ImportedPawnVisual";
                pawnVisual.transform.localPosition = new Vector3(pieceVisualLocalOffset.x, 0f, pieceVisualLocalOffset.z);
                FitImportedPieceToBoard(
                    pawnVisual.transform,
                    boardAnchor.position.y + importedPieceBoardClearanceMeters);
            }

            Transform bounds = visuals.Find("BoundsCollider");
            if (bounds != null)
            {
                bounds.localPosition = pawnBoundsLocalPosition;
                bounds.localScale = pawnBoundsLocalScale;
            }
        }

        MiniChessSnapPiece snapPiece = pieceRoot.GetComponent<MiniChessSnapPiece>();
        if (snapPiece == null)
        {
            snapPiece = pieceRoot.gameObject.AddComponent<MiniChessSnapPiece>();
        }

        snapPiece.RefreshInteractionReferences();
        Transform homeTile = _tileTargets[file, rank];
        snapPiece.ConfigureHardcodedTileSnap(target, markerRenderer, homeTile, snapTiles);
        snapPiece.LockVerticalPosition(SquareWorldPosition(file, rank, importedPieceBoardClearanceMeters).y);
        snapPiece.SetInteractable(false);
        return snapPiece;
    }

    private void CreateAllSnapTiles(Transform parent)
    {
        for (int file = FileA; file <= FileD; file++)
        {
            for (int rank = Rank1; rank <= Rank4; rank++)
            {
                Transform tile = CreateSquareTarget(
                    $"ChessSnapTile_{SquareName(file, rank)}",
                    file,
                    rank,
                    parent,
                    activeMarkerColor,
                    out _);
                _tileTargets[file, rank] = tile;
                _snapTiles.Add(tile);
            }
        }
    }

    private static string SquareName(int file, int rank)
    {
        char fileName = (char)('A' + file);
        return $"{fileName}{rank + 1}";
    }

    private void DestroyCapturedPiece(ref Transform piece)
    {
        if (piece == null)
        {
            return;
        }

        GameObject captured = piece.gameObject;
        _generatedObjects.Remove(captured);
        Destroy(captured);
        piece = null;
    }

    private void EnsureMetaHandGrabPipeline(Transform pieceRoot, Rigidbody rb)
    {
        if (pieceRoot == null || rb == null)
        {
            return;
        }

        Grabbable pointable = pieceRoot.GetComponent<Grabbable>();

        BoxCollider grabProxy = pieceRoot.GetComponent<BoxCollider>();
        if (grabProxy == null)
        {
            grabProxy = pieceRoot.gameObject.AddComponent<BoxCollider>();
        }

        grabProxy.isTrigger = true;
        grabProxy.center = pawnBoundsLocalPosition;
        grabProxy.size = pawnBoundsLocalScale;

        HandGrabInteractable handGrab = pieceRoot.GetComponent<HandGrabInteractable>();
        if (handGrab == null)
        {
            handGrab = pieceRoot.gameObject.AddComponent<HandGrabInteractable>();
        }

        handGrab.InjectRigidbody(rb);
        if (pointable != null)
        {
            handGrab.InjectOptionalPointableElement(pointable);
        }

        DistanceHandGrabInteractable distanceHandGrab = pieceRoot.GetComponent<DistanceHandGrabInteractable>();
        if (distanceHandGrab == null)
        {
            distanceHandGrab = pieceRoot.gameObject.AddComponent<DistanceHandGrabInteractable>();
        }

        distanceHandGrab.InjectAllDistanceHandGrabInteractable(
            handGrab.SupportedGrabTypes,
            rb,
            handGrab.PinchGrabRules,
            handGrab.PalmGrabRules);
        distanceHandGrab.InjectOptionalHandGrabPoses(new List<HandGrabPose>(handGrab.HandGrabPoses));
        if (pointable != null)
        {
            distanceHandGrab.InjectOptionalPointableElement(pointable);
        }
    }

    private Transform CreateStaticPiece(string name, GameObject prefab, int file, int rank, Transform parent)
    {
        if (prefab == null)
        {
            return null;
        }

        GameObject instance = Instantiate(prefab, parent);
        instance.name = name;
        instance.transform.position = SquareWorldPosition(file, rank, importedPieceBoardClearanceMeters);
        FitImportedPieceToBoard(instance.transform, boardAnchor.position.y + importedPieceBoardClearanceMeters);
        PrepareStaticPiecePhysics(instance);
        _generatedObjects.Add(instance);
        return instance.transform;
    }

    private static void PrepareStaticPiecePhysics(GameObject instance)
    {
        if (instance == null)
        {
            return;
        }

        Rigidbody[] rigidbodies = instance.GetComponentsInChildren<Rigidbody>(true);
        for (int i = 0; i < rigidbodies.Length; i++)
        {
            Rigidbody rb = rigidbodies[i];
            if (rb == null)
            {
                continue;
            }

            rb.velocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.useGravity = false;
            rb.isKinematic = true;
            rb.detectCollisions = false;
        }

        Collider[] colliders = instance.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] != null)
            {
                colliders[i].enabled = false;
            }
        }
    }

    private Transform CreateSquareTarget(
        string name,
        int file,
        int rank,
        Transform parent,
        Color markerColor,
        out Renderer markerRenderer)
    {
        GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
        marker.name = name;
        marker.transform.SetParent(parent, false);
        marker.transform.position = SquareWorldPosition(file, rank, -0.0015f);
        marker.transform.rotation = Quaternion.identity;
        marker.transform.localScale = new Vector3(squareSizeMeters * 0.82f, 0.0025f, squareSizeMeters * 0.82f);

        Collider collider = marker.GetComponent<Collider>();
        if (collider != null)
        {
            collider.isTrigger = true;
        }

        markerRenderer = marker.GetComponent<Renderer>();
        ApplyMarkerColor(markerRenderer, markerColor);
        markerRenderer.enabled = false;
        _generatedObjects.Add(marker);
        return marker.transform;
    }

    private IEnumerator MovePieceToSquare(Transform piece, Vector3 destination, float durationSeconds)
    {
        Vector3 start = piece.position;
        Quaternion fixedRotation = piece.rotation;

        float elapsed = 0f;
        while (elapsed < durationSeconds)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / durationSeconds);
            float eased = Mathf.SmoothStep(0f, 1f, t);
            piece.position = Vector3.Lerp(start, destination, eased);
            piece.rotation = fixedRotation;
            yield return null;
        }

        piece.SetPositionAndRotation(destination, fixedRotation);
    }

    private Vector3 SquareWorldPosition(int file, int rank, float yOffsetMeters)
    {
        Vector3 center = boardAnchor.position + boardCenterOffset;
        float xOffset = (file - 1.5f) * squareSizeMeters;
        float zOffset = (rank - 1.5f) * squareSizeMeters;
        return center + new Vector3(xOffset, yOffsetMeters, zOffset);
    }

    private void HideLegacyPlaceholders()
    {
        SetInactiveIfFound("PuzzlePawnA");
        SetInactiveIfFound("PuzzlePawnB");
        SetInactiveIfFound("PuzzlePawnC");
        SetInactiveIfFound("TempImportedPawn");
        SetInactiveIfFound("TempImportedKing");
        SetInactiveIfFound("KnightTriggerTarget");
        SetInactiveIfFound("ResponseTarget");
        SetInactiveIfFound("ChessMoveMarker");
    }

    private void SetInactiveIfFound(string objectName)
    {
        GameObject existing = GameObject.Find(objectName);
        if (existing != null)
        {
            existing.SetActive(false);
        }
    }

    private void ApplyMarkerColor(Renderer renderer, Color color)
    {
        if (renderer == null)
        {
            return;
        }

        var propertyBlock = new MaterialPropertyBlock();
        propertyBlock.SetColor("_Color", color);
        propertyBlock.SetColor("_BaseColor", color);
        propertyBlock.SetColor("_EmissionColor", color * 0.65f);
        renderer.SetPropertyBlock(propertyBlock);
    }

    private void FitImportedPieceToBoard(Transform pieceTransform, float desiredBaseY)
    {
        if (pieceTransform == null)
        {
            return;
        }

        Quaternion authoredRotation = pieceTransform.localRotation;
        Vector3 authoredScale = pieceTransform.localScale;

        pieceTransform.localRotation = authoredRotation * Quaternion.Euler(pieceVisualLocalEuler);

        Bounds bounds = CalculateRenderableBounds(pieceTransform);
        float footprint = Mathf.Max(bounds.size.x, bounds.size.z);
        if (footprint > 0.0001f)
        {
            float targetFootprint = squareSizeMeters * importedPieceFootprintRatio;
            float scaleMultiplier = targetFootprint / footprint;
            pieceTransform.localScale = Vector3.Scale(authoredScale * scaleMultiplier, pieceVisualLocalScale);
        }
        else
        {
            pieceTransform.localScale = Vector3.Scale(authoredScale, pieceVisualLocalScale);
        }

        bounds = CalculateRenderableBounds(pieceTransform);
        pieceTransform.position += Vector3.up * (desiredBaseY - bounds.min.y);
    }

    private static Bounds CalculateRenderableBounds(Transform root)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(includeInactive: false);
        if (renderers.Length <= 0)
        {
            return new Bounds(root.position, Vector3.zero);
        }

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
        {
            bounds.Encapsulate(renderers[i].bounds);
        }

        return bounds;
    }
}
