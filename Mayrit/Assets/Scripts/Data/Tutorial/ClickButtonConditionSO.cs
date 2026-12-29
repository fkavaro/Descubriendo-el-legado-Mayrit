using UnityEngine;
using UnityEngine.UIElements;

[CreateAssetMenu(fileName = "ClickButtonConditionSO", menuName = "Scriptable Objects/Tutorial Conditions/Click Button")]
public class ClickButtonConditionSO : ATutorialStepConditionSO
{
    [SerializeField] string _buttonName;
    VisualElement _root;
    Button _button;

    public override void SetUIRoot(VisualElement root)
    {
        _root = root;
    }

    public override void BeginListening()
    {
        if (_root == null)
        {
            Debug.LogWarning("ClickButtonConditionSO has no UI root assigned.");
            return;
        }

        _button = _root.Q<Button>(_buttonName);
        if (_button == null)
        {
            Debug.LogWarning($"Button '{_buttonName}' not found for tutorial condition.");
            return;
        }

        _button.clicked += OnClicked;
    }

    public override void EndListening()
    {
        if (_button != null) _button.clicked -= OnClicked;
        _button = null;
    }

    void OnClicked()
    {
        EndListening();
        MarkCompleted();
    }
}