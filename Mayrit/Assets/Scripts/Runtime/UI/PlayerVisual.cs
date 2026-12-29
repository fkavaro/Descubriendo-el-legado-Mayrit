using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine.UIElements;

[RequireComponent(typeof(PanelRenderer))]
public class PlayerVisual : Billboard
{
    #region EDITOR PROPERTIES
    [SerializeField] DataSO _data;
    [Space]
    [SerializeField] OrbitalCameraSettings _orbitalCameraSettings;
    #endregion

    #region INTERNAL PROPERTIES
    PlayableCharacter PlayableCharacter => _gameManager.PlayableCharacter;

    PanelRenderer _panelRenderer;
    int _uiVersion = -1;
    bool _isShownByTutorial = true;
    Button _playerButton;

    // Dependency Injection
    GameManager _gameManager;
    UISystem _uiSystem;
    TutorialManager _tutorialManager;
    #endregion

    #region LIFE CYCLLE
    void Awake()
    {
        // PanelRenderer only gives access to its root element through this callback
        _panelRenderer = GetComponent<PanelRenderer>();
        _panelRenderer.RegisterUIReloadCallback(OnUIReload);
    }

    void OnDestroy()
    {
        _panelRenderer.UnregisterUIReloadCallback(OnUIReload);
    }

    protected override void Start()
    {
        base.Start();

        // Get dependencies from Service Locator
        _gameManager = ServiceLocator.Instance.Get<GameManager>();
        _uiSystem = ServiceLocator.Instance.Get<UISystem>();
        _tutorialManager = ServiceLocator.Instance.Get<TutorialManager>();

        // Subscribe to events and callbacks
        _gameManager.StateChangedEvent += OnGameStateChanged;
        _tutorialManager.ShowPlayerFollowerEvent += OnShowPlayerFollowerTutorialEvent;
        _tutorialManager.TutorialCompletedEvent += OnTutorialCompleted;
    }

    void OnDisable()
    {
        // Unsubscribe from events and callbacks
        _gameManager.StateChangedEvent -= OnGameStateChanged;
        _tutorialManager.ShowPlayerFollowerEvent -= OnShowPlayerFollowerTutorialEvent;
        _tutorialManager.TutorialCompletedEvent -= OnTutorialCompleted;
    }
    #endregion

    #region PRIVATE METHODS
    void ApplyTutorialVisibility()
    {
        if (_playerButton != null)
            _playerButton.style.display = _isShownByTutorial ? DisplayStyle.Flex : DisplayStyle.None;
    }

    void LocateOverPlayer()
    {
        if (_playerButton == null) return;

        if (!_gameManager.IsInAerialState || PlayableCharacter == null)
        {
            _playerButton.visible = false;
            return;
        }

        _playerButton.visible = true;
        transform.position = PlayableCharacter.transform.position + 10 * Vector3.up;

        _orbitalCameraSettings.Target = PlayableCharacter.transform;
        _data = PlayableCharacter.CharacterData;
    }
    #endregion

    #region CALLBACK METHODS

    void OnUIReload(PanelRenderer panelRenderer, VisualElement root, int version)
    {
        if (version == _uiVersion) return;
        _uiVersion = version;

        _playerButton = root.Q<Button>(name: "PlayerButton");
        if (_playerButton == null)
        {
            Debug.LogWarning("PlayerButtonVisual: No Button with name 'PlayerButton' was found in the UI.");
            return;
        }

        _playerButton.visible = false;
        _playerButton.RegisterCallback<ClickEvent>(OnPlayerButtonClick);

        // The UI may load after the game state and tutorial events have been raised
        ApplyTutorialVisibility();
        if (_gameManager != null)
            LocateOverPlayer();
    }

    void OnGameStateChanged()
    {
        LocateOverPlayer();
    }

    void OnPlayerButtonClick(ClickEvent evt)
    {
        if (_data == null)
        {
            Debug.LogWarning($"[PlayerVisual] No information to show.", this);
            return;
        }

        if (_orbitalCameraSettings.Target == null)
        {
            Debug.LogWarning($"[PlayerVisual] Can't orbit around null target.", this);
            return;
        }

        _uiSystem.InvokeSelectedPOIEvent(_data, _orbitalCameraSettings);
    }

    void OnShowPlayerFollowerTutorialEvent(bool isShown)
    {
        _isShownByTutorial = isShown;
        ApplyTutorialVisibility();
    }

    void OnTutorialCompleted()
    {
        _tutorialManager.ShowPlayerFollowerEvent -= OnShowPlayerFollowerTutorialEvent;
        _tutorialManager.TutorialCompletedEvent -= OnTutorialCompleted;
    }
    #endregion
}
