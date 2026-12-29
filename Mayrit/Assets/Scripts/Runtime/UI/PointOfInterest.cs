using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

[RequireComponent(typeof(PanelRenderer))]
public class PointOfInterest : Billboard
{
    #region EDITOR PROPERTIES
    [Header("Point of interest information")]
    [SerializeField] DataSO _data;
    [SerializeField] OrbitalCameraSettings _orbitalStateSetting;
    [Header("Height Adjustment")]
    [SerializeField] bool _hideIfTooFar = true;
    [SerializeField] bool _fixHeight = false;
    [SerializeField] AnimationCurve _heightMultiplierCurve;
    [SerializeField] float _cameraDistance;
    [SerializeField] float _currentHeightOffset;
    #endregion

    #region INTERNAL PROPERTIES
    public DataSO Data => _data;
    public OrbitalCameraSettings OrbitalCameraSettings => _orbitalStateSetting;

    float OriginalHeight => _originalPosition.y;
    float CameraDistance => Vector3.Distance(_originalPosition, _mainCamera.transform.position);

    PanelRenderer _panelRenderer;
    int _uiVersion = -1;
    Label _nameLabel;
    Button _nameButton;
    Vector3 _originalPosition;
    [HideInInspector] public bool IsBlocked = false;
    [HideInInspector] public bool IsSetAsShown = false;
    bool _shownDueToTutorial = true;

    // Dependency Injection
    GameManager _gameManager;
    UISystem _uiSystem;
    TutorialManager _tutorialManager;
    #endregion

    #region LIFE CYCLE
    void OnEnable()
    {
        if (_data == null)
        {
            Debug.LogWarning($"[PointOfInterest] No information assigned to {gameObject.name}. Please assign a DataSO.", this);
            return;
        }

        if (_orbitalStateSetting.Target == null)
            _orbitalStateSetting.Target = transform;
    }

    void Awake()
    {
        _panelRenderer = GetComponent<PanelRenderer>();
        _originalPosition = transform.position;

        // PanelRenderer only gives access to its root element through this callback
        _panelRenderer.RegisterUIReloadCallback(OnUIReload);
    }

    void OnDestroy()
    {
        _panelRenderer.UnregisterUIReloadCallback(OnUIReload);
    }

    protected override void Start()
    {
        base.Start();

        _gameManager = ServiceLocator.Instance.Get<GameManager>();
        _uiSystem = ServiceLocator.Instance.Get<UISystem>();
        _tutorialManager = ServiceLocator.Instance.Get<TutorialManager>();

        _gameManager.StateChangedEvent += OnGameStateChanged;
        _gameManager.POIsDisplayToggledEvent += OnVisualizationToggled;
        _tutorialManager.ShowPointsOfInterestEvent += OnShowInTutorialEvent;
        _tutorialManager.TutorialCompletedEvent += OnTutorialCompleted;

        IsShown = true;
    }

    protected override void Update()
    {
        if (IsShown)
            base.Update();

        if (_hideIfTooFar)
            IsShown = !_isTooFar;

        if (!_fixHeight) return;

        _cameraDistance = CameraDistance;
        _currentHeightOffset = _heightMultiplierCurve.Evaluate(_cameraDistance);

        transform.position = new Vector3(transform.position.x, OriginalHeight + _currentHeightOffset, transform.position.z);
    }

    void OnDisable()
    {
        if (_gameManager != null)
        {
            _gameManager.StateChangedEvent -= OnGameStateChanged;
            _gameManager.POIsDisplayToggledEvent -= OnVisualizationToggled;
        }

        if (_tutorialManager != null)
        {
            _tutorialManager.ShowPointsOfInterestEvent -= OnShowInTutorialEvent;
            _tutorialManager.TutorialCompletedEvent -= OnTutorialCompleted;
        }
    }
    #endregion

    #region PRIVATE METHODS
    bool SetupElements(VisualElement root)
    {
        _nameButton?.UnregisterCallback<ClickEvent>(OnClicked);
        _nameLabel = root.Q<Label>("Name");
        _nameButton = root.Q<Button>("NameButton");

        if (_nameLabel == null)
        {
            Debug.LogWarning("[PointOfInterest] No Label with name 'Name' was found in the UI.", this);
            return false;
        }

        if (_nameButton == null)
        {
            Debug.LogWarning("[PointOfInterest] No Button with name 'NameButton' was found in the UI.", this);
            return false;
        }

        if (_data != null)
            _nameLabel.text = _data.Header;
        _nameButton.RegisterCallback<ClickEvent>(OnClicked);
        return true;
    }
    #endregion

    #region PUBLIC METHODS
    public bool IsShown
    {
        get => _panelRenderer.enabled;
        set
        {
            if (_gameManager == null) return;

            bool resolvedValue = value
                && (!IsBlocked || IsSetAsShown)
                && _gameManager.ArePOIsVisualized
                && _gameManager.IsInAerialState
                && _shownDueToTutorial;

            if (_panelRenderer.enabled == resolvedValue) return;

            _panelRenderer.enabled = resolvedValue;

            if (resolvedValue)
                base.Update();
        }
    }
    #endregion

    #region CALLBACK METHODS

    void OnUIReload(PanelRenderer panelRenderer, VisualElement root, int version)
    {
        if (version == _uiVersion) return;
        _uiVersion = version;

        SetupElements(root);
    }

    void OnClicked(ClickEvent evt)
    {
        if (_orbitalStateSetting.Target == null)
        {
            Debug.LogWarning($"[PointOfInterest] can't orbit around null target.", this);
            return;
        }

        _uiSystem.InvokeSelectedPOIEvent(_data, _orbitalStateSetting);
    }

    void OnGameStateChanged() => IsShown = true;

    void OnVisualizationToggled(bool value) => IsShown = value;

    void OnShowInTutorialEvent(bool areShown)
    {
        _shownDueToTutorial = areShown;
        IsShown = _shownDueToTutorial;
    }

    void OnTutorialCompleted()
    {
        _tutorialManager.ShowPointsOfInterestEvent -= OnShowInTutorialEvent;
        _tutorialManager.TutorialCompletedEvent -= OnTutorialCompleted;
    }
    #endregion

    #region DEBUG GIZMOS
    void OnDrawGizmos()
    {
#if UNITY_EDITOR
        if (Data != null)
            UnityEditor.Handles.Label(transform.position, string.IsNullOrEmpty(Data.Header) ? name : Data.Header);
#endif
    }
    #endregion
}
