using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine.UIElements;

[RequireComponent(typeof(PanelRenderer))]
public class UISystem : ABehaviourEntity<StackFiniteStateMachine<AUIState>>
{
    #region PROPERTY HELPERS

    public bool IsInMainMenuState => _sfsm.IsCurrentState(_mainMenuState);
    public MainMenu_UIState MainMenuState => _mainMenuState;
    public bool IsInAerialHUDState => _sfsm.IsCurrentState(_aerialHUDState);
    public AerialHUD_UIState AerialHUDState => _aerialHUDState;
    public bool IsInPlayerHUDState => _sfsm.IsCurrentState(_playerHUDState);
    public PlayerHUD_UIState PlayerHUDState => _playerHUDState;
    public bool IsInPauseState => _sfsm.IsCurrentState(_pauseState);
    public PauseMenu_UIState PauseState => _pauseState;
    public bool IsInInformationDisplayState => _sfsm.IsCurrentState(_informationDisplayState);
    public InformationDisplay_UIState InformationDisplayState => _informationDisplayState;
    public bool IsInSettingsMenuState => _sfsm.IsCurrentState(_settingsMenuState);
    public SettingsMenu_UIState SettingsMenuState => _settingsMenuState;
    public bool IsInLoadingScreenState => _sfsm.IsCurrentState(_loadingScreenState);
    public LoadingScreen_UIState LoadingScreenState => _loadingScreenState;
    public bool IsInCreditsScreenState => _sfsm.IsCurrentState(_creditsScreenState);
    public CreditsScreen_UIState CreditsScreenState => _creditsScreenState;

    public VisualElement Root => _root;
    public bool IsUIReady => _root != null;
    public bool IsCursorOverUI => BehaviourSystem.CurrentState?.IsCursorOverUI() ?? false;
    public Vector2 PlayerFollowerScreenMargin => _playerFollowerScreenMargin;
    public Vector2 PlayerFollowerPositionOffset => _playerFollowerPositionOffset;
    #endregion

    #region EDITOR PROPERTIES
    [Header("Fade animation")]
    [SerializeField] float _fadeInDuration = 1f;
    [SerializeField] float _fadeOutDuration = 1f;

    [Header("Player Follower")]
    [SerializeField] Vector2 _playerFollowerScreenMargin = new(100f, 100f);
    [SerializeField] Vector2 _playerFollowerPositionOffset = new(25f, 25f);
    #endregion

    #region INTERNAL PROPERTIES
    PanelRenderer _panelRenderer;
    VisualElement _root;
    event Action UIReadyEvent;
    ContextualPanelComponent _contextualPanelComponent;

    // Events
    public event Action StateChangedEvent;
    public event Action<DataSO, OrbitalCameraSettings> POISelectedEvent;
    public event Action TourResetEvent;

    // Stack FSM
    StackFiniteStateMachine<AUIState> _sfsm;
    MainMenu_UIState _mainMenuState;
    AerialHUD_UIState _aerialHUDState;
    PlayerHUD_UIState _playerHUDState;
    PauseMenu_UIState _pauseState;
    InformationDisplay_UIState _informationDisplayState;
    SettingsMenu_UIState _settingsMenuState;
    LoadingScreen_UIState _loadingScreenState;
    CreditsScreen_UIState _creditsScreenState;

    // Dependency Injection
    GameManager _gameManager;
    #endregion

    #region INHERITED
    public override StackFiniteStateMachine<AUIState> DefineBehaviourSystem()
    {
        _sfsm = new(this);

        _contextualPanelComponent = new(this, _fadeInDuration, _fadeOutDuration);

        // States initialization (their visual elements are bound in BindStates, once the UI is loaded)
        _mainMenuState = new(this, _fadeInDuration, _fadeOutDuration);
        _aerialHUDState = new(this, _fadeInDuration * 5f, _fadeOutDuration);
        _playerHUDState = new(this, _fadeInDuration, _fadeOutDuration);
        _pauseState = new(this, _fadeInDuration, _fadeOutDuration);
        _informationDisplayState = new(this, _fadeInDuration, _fadeOutDuration, _contextualPanelComponent);
        _settingsMenuState = new(this, 0f, 0f);
        _loadingScreenState = new(this, _fadeInDuration, _fadeOutDuration, _contextualPanelComponent);
        _creditsScreenState = new(this, 0f, 0f);

        _sfsm.SwitchedStateEvent += OnSwitchedState;
        _sfsm.SetInitialState(_mainMenuState);

        return _sfsm;
    }
    #endregion

    #region LIFE CYCLE
    protected override void Awake()
    {
        base.Awake();

        ServiceLocator.Instance.Register(this);

        // PanelRenderer only gives access to its root element through this callback
        _panelRenderer = GetComponent<PanelRenderer>();
        _panelRenderer.RegisterUIReloadCallback(OnUIReload);
    }

    void OnDestroy()
    {
        _panelRenderer?.UnregisterUIReloadCallback(OnUIReload);
    }

    protected override void Start()
    {
        //base.Start(); When main menu scene is loaded

        _gameManager = ServiceLocator.Instance.Get<GameManager>();

        if (_gameManager == null)
            Debug.LogWarning("UISystem: No GameManager found in ServiceLocator on Start");

        _gameManager.MilestoneChangedEvent += OnMilestoneChanged;
    }

    private void OnMilestoneChanged(Milestone_DataSO milestoneData)
    {
        _playerHUDState.Reset();
        _aerialHUDState.UpdateMilestoneData(milestoneData);
    }

    void OnDisable()
    {
        ServiceLocator.Instance.Unregister(this);
    }
    #endregion

    #region STATE HANDLERS
    public void SwitchToMainMenuState() => _sfsm?.SwitchState(_mainMenuState);
    public void SwitchToAerialHUDState() => _sfsm?.SwitchState(_aerialHUDState);
    public void SwitchToPlayerHUDState() => _sfsm?.SwitchState(_playerHUDState);
    public void SwitchToPauseState() => _sfsm?.SwitchState(_pauseState);
    public void SwitchToInformationDisplayState() => _sfsm?.SwitchState(_informationDisplayState);
    public void SwitchToInformationDisplayState(DataSO data)
    {
        _informationDisplayState.DataToShow = data;
        _sfsm?.SwitchState(_informationDisplayState);
    }
    public void SwitchToSettingsMenuState() => _sfsm?.SwitchState(_settingsMenuState);
    public void SwitchToLoadingScreenState() => _sfsm?.SwitchState(_loadingScreenState);
    public void SwitchToCreditsScreenState() => _sfsm?.SwitchState(_creditsScreenState);
    #endregion

    #region PUBLIC METHODS
    /// <summary>
    /// Runs the callback as soon as the UI is loaded (immediately if it already is).
    /// </summary>
    public void WhenUIReady(Action callback)
    {
        if (IsUIReady)
            callback();
        else
            UIReadyEvent += callback;
    }
    #endregion

    #region UI LOADING
    void OnUIReload(PanelRenderer panelRenderer, VisualElement root, int version)
    {
        // The states are bound only once, to avoid registering their callbacks twice
        if (IsUIReady)
            return;

        _root = root;
        BindStates();

        UIReadyEvent?.Invoke();
        UIReadyEvent = null;
    }

    void BindStates()
    {
        _contextualPanelComponent.AwakeState();
        _mainMenuState.AwakeState();
        _aerialHUDState.AwakeState();
        _playerHUDState.AwakeState();
        _pauseState.AwakeState();
        _informationDisplayState.AwakeState();
        _settingsMenuState.AwakeState();
        _loadingScreenState.AwakeState();
        _creditsScreenState.AwakeState();
    }
    #endregion

    #region CALLBACK METHODS
    void OnSwitchedState()
    {
        StateChangedEvent?.Invoke();
    }

    public IEnumerator ResetTourAndPlayerFadeInCoroutine()
    {
        yield return FadeInBlackLoadingScreenCoroutine();
        _playerHUDState.ShownCompletedTourVisual = false;
        yield return new WaitForSeconds(_fadeInDuration);
        TourResetEvent?.Invoke();
        yield return FadeOutBlackLoadingScreenCoroutine();
    }
    #endregion

    #region COROUTINES
    public IEnumerator FadeInLoadingScreenCoroutine()
    {
        SwitchToLoadingScreenState();
        yield return _loadingScreenState.FadeInCoroutine();
    }

    public IEnumerator FadeOutLoadingScreenCoroutine()
    {
        // Fade out after continue button is clicked in loading screen
        while (!_loadingScreenState.IsContinueClicked)
            yield return null;
        yield return _loadingScreenState.FadeOutCoroutine();
    }

    public IEnumerator FadeInBlackLoadingScreenCoroutine()
    {
        SwitchToLoadingScreenState();
        yield return _loadingScreenState.BlackFadeInCoroutine();
    }

    public IEnumerator FadeOutBlackLoadingScreenCoroutine()
    {
        yield return _loadingScreenState.BlackFadeOutCoroutine();
    }

    public void InvokeSelectedPOIEvent(DataSO data, OrbitalCameraSettings orbitalStateSetting)
    {
        POISelectedEvent?.Invoke(data, orbitalStateSetting);
    }
    #endregion
}
