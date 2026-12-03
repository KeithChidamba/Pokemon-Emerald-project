using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;


public class InteractionHandler : MonoBehaviour,IInjectable
{
    [SerializeField] LayerMask interactable;
    [SerializeField] Transform interactionPoint;
    private bool _canCheckForInteraction;
    private bool _stopInteractions;
    private bool _interactionCooldown;
    public Tilemap waterTilemap;
    public Tilemap interactionTilemap;
    [SerializeField]private List<OverworldInteractionType> restrictedInteractions = new();
    
    private OverworldActionsHandler _overworldActions;
    private InputStateHandler _inputStateHandler;
    private DialogueHandler _dialogueHandler;
    private PlayerMovementHandler _playerMovementHandler;
    private AreaManager _areaManager;
    private OverworldState _overworldState;
    
    public void Inject(ServiceContainer container)
    {
        _dialogueHandler = container.Resolve<DialogueHandler>();
        _overworldActions = container.Resolve<OverworldActionsHandler>();
        _inputStateHandler = container.Resolve<InputStateHandler>();
        _playerMovementHandler = container.Resolve<PlayerMovementHandler>();
        _areaManager = container.Resolve<AreaManager>();
        _overworldState = container.Resolve<OverworldState>();
    }
    public void OnInject()
    {
        _stopInteractions = false;
        _canCheckForInteraction = true;
        gameObject.SetActive(true);
    }
    
    public void SetInteractionRestrictions(List<OverworldInteractionType> restrictions)
    {
        restrictedInteractions.AddRange(restrictions);
    }
    public void ClearRestrictions()
    {
        restrictedInteractions.Clear();
    }
    private void Update()
    {
        if(_inputStateHandler.IsEmptyState && !_stopInteractions)
        {
            if (InputSourceHandler.InputPressed(ControlEvent.Confirm) ||  InputSourceHandler.InputPressed(ControlEvent.UseSpecialItem))
            {
                if (_canCheckForInteraction) RaycastForInteraction();
            }
            
            if (InputSourceHandler.InputRelease(ControlEvent.Confirm) || InputSourceHandler.InputRelease(ControlEvent.UseSpecialItem))
            {
                _canCheckForInteraction = true;
            }
        }
    }
    public void DisableInteraction()
    {
        _stopInteractions = true;
    }
    public void AllowInteraction()
    {
        if (_interactionCooldown) return;
        _interactionCooldown = true;
        StartCoroutine(SetInteractionAllowed());
    }

    private IEnumerator SetInteractionAllowed()
    {
        yield return new WaitForSeconds(1f);
        _stopInteractions = false;
        _interactionCooldown = false;
    }
    
    private void RaycastForInteraction()
    {
        _canCheckForInteraction = false;

        var directionVector = _playerMovementHandler.GetPlayerDirectionAsVector2();

        Vector2 origin = (Vector2)interactionPoint.position + directionVector * 0.1f;
       
         var hit = Physics2D.Raycast(
             origin,
             directionVector,
             1f,interactable
         );
        var playerPos = _playerMovementHandler.GetPlayerPosition();
        var tileInFrontOfPlayer = new Vector3(playerPos.x + directionVector.x, playerPos.y + directionVector.y, 0);
        
        if (hit.transform)
        {
            if (InputSourceHandler.InputPressed(ControlEvent.Confirm))
            {
                var possibleNpcInteractable = _areaManager.CheckForNpcPosition(tileInFrontOfPlayer);
                if (possibleNpcInteractable is not null) 
                {
                    SoundManager.Play(UiId.Select);
                    _dialogueHandler.StartInteraction(possibleNpcInteractable); 
                }
                else
                {
                    var interactableTile = PlayerTileHandler.FindTileAtPosition<InteractionTile>(interactionTilemap,tileInFrontOfPlayer);
                    if (interactableTile is not null)
                    {
                        if(!restrictedInteractions.Contains(interactableTile.interaction.overworldInteraction))
                        {
                            SoundManager.Play(UiId.Select);
                            _dialogueHandler.StartInteraction(interactableTile.interaction);
                        }
                    }
                    else
                    {
                        var interactableObject = hit.transform.GetComponent<OverworldInteractable>();
                        if (interactableObject is not null)
                        {
                            if(!restrictedInteractions.Contains(interactableObject.interaction.overworldInteraction))
                            {
                                SoundManager.Play(UiId.Select);
                                _dialogueHandler.StartInteraction(interactableObject);
                            }
                        }
                        else
                        {
                            _overworldState.CheckForItemAtPosition(tileInFrontOfPlayer);
                        }
                    }
                }
            }
            if (restrictedInteractions.Contains(OverworldInteractionType.Fish))
            {
                return;
            }
            if (InputSourceHandler.InputPressed(ControlEvent.UseSpecialItem)
                && _overworldActions.IsEquipped(Equipable.FishingRod))
            {
                if (hit.transform.gameObject.CompareTag("Water"))
                {
                    EncounterTable tableOfEncounter;
                    var animatedWaterTile = PlayerTileHandler.FindTileAtPosition<AnimatedEncounterTile>(waterTilemap,tileInFrontOfPlayer);
                    if (animatedWaterTile is null)
                    {
                        var stillWaterTile = PlayerTileHandler.FindTileAtPosition<EncounterTile>(waterTilemap,tileInFrontOfPlayer);
                        if (stillWaterTile is null)
                        {
                            Debug.LogError($"hit water tilemap but no tile data, position:{tileInFrontOfPlayer}");
                            return;
                        }
                        tableOfEncounter = stillWaterTile.table;
                    }
                    else
                    {
                        tableOfEncounter = animatedWaterTile.table;
                    }
                    SoundManager.Play(UiId.Select);
                    
                    _overworldActions.fishingTable = (FishingEncounterTable)tableOfEncounter;
                    if (_overworldActions.fishingTable.fishingTables.Length == 0)
                    {
                        _dialogueHandler.DisplayDetails("Cant fish here");
                        Debug.LogError($"Fishing table found at tile has no entries for any required rod. tile position {tileInFrontOfPlayer}");
                        return;
                    }
                    _dialogueHandler.DisplayCustomOptions("Would you like to fish for pokemon"
                       , new[]{"Yes", "No"},
                       new Action[] { _overworldActions.PlayFishingAnimation, _dialogueHandler.EndDialogue }
                       ,OverworldInteractionType.Fish);
                }
                else
                {
                    _dialogueHandler.DisplayDetails("Cant fish here");
                }
            }
        }
        else
        {
            if (restrictedInteractions.Contains(OverworldInteractionType.Fish)) return;
            if (InputSourceHandler.InputPressed(ControlEvent.UseSpecialItem)
                && _overworldActions.IsEquipped(Equipable.FishingRod))
            {
                _dialogueHandler.DisplayDetails("Cant fish here");
            }
        }
        
    }
}
