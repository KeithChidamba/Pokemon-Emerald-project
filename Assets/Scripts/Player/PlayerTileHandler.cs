using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Tilemaps;
using Random = UnityEngine.Random;

public class PlayerTileHandler : MonoBehaviour,IInjectable
{
    [SerializeField] private TMP_Text repelCounter;
    [SerializeField] private Transform interactionPoint;
    public Tilemap encounterTilemap;
    public Tilemap areaSwitchTilemap;
    [SerializeField]private bool repellingPokemon;
    [SerializeField]private int repelDuration;
    
    public SpriteRenderer grassRenderer;
    [SerializeField] private Sprite[] grassSprites;
    
    private PlayerMovementHandler _playerMovementHandler;
    private EncounterHandler  _encounterHandler;
    private AreaManager  _areaHandler;
    private GameUiHandler _gameUiHandler;
    private DialogueHandler _dialogueHandler;
    
    public void Inject(ServiceContainer container)
    {
        _encounterHandler = container.Resolve<EncounterHandler>();
        _playerMovementHandler = container.Resolve<PlayerMovementHandler>();
        _areaHandler = container.Resolve<AreaManager>();
        _gameUiHandler = container.Resolve<GameUiHandler>();
        _dialogueHandler = container.Resolve<DialogueHandler>();
        
        gameObject.SetActive(true);
    }

    public void OnInject()
    {
        _playerMovementHandler.OnNewTile += CheckGrass;
        _playerMovementHandler.OnNewTile += UseRepel;
        _playerMovementHandler.OnNewTile += SwitchArea;
    }

    public void ActivateRepel(int numSteps)
    {
        repelDuration = numSteps;
        repellingPokemon = true;
        
        repelCounter.gameObject.SetActive(true);
        repelCounter.text = $"Repel Remaining : {repelDuration}";
    }

    private void UseRepel()
    {
        if (repellingPokemon)
        {
            repelDuration--;
           
            if (repelDuration > 0)
            {
                repellingPokemon = true;
                repelCounter.text = $"Repel Remaining : {repelDuration}";
            }
            else
            {
                _dialogueHandler.DisplayDetails("Repel Depleted!");
                repelCounter.gameObject.SetActive(false);
                repellingPokemon = false;
            }
        }
    }
    private void SwitchArea()
    {
        var tile = FindTileAtPosition<AreaSwitchTile>(areaSwitchTilemap,transform.position);
        if (tile is null) return;
        _areaHandler.SwitchToArea(tile.areaData.areaName);
    }
    
    private IEnumerator AnimateGrass()
    {
        _playerMovementHandler.characterSpriteMaskRenderer.gameObject.SetActive(true);
        grassRenderer.gameObject.SetActive(true);
        grassRenderer.sprite = grassSprites[0];
        yield return new WaitForSecondsRealtime(0.05f);
        grassRenderer.sprite = grassSprites[1];
        yield return new WaitForSecondsRealtime(0.05f);
        grassRenderer.sprite = grassSprites[2];
        yield return new WaitForSecondsRealtime(0.05f);
        grassRenderer.sprite = grassSprites[3];
        yield return new WaitForSecondsRealtime(0.05f);
    }

    private void CheckGrass()
    {
        grassRenderer.gameObject.SetActive(false);
        _playerMovementHandler.characterSpriteMaskRenderer.gameObject.SetActive(false);
        var tile = FindTileAtPosition<EncounterTile>(encounterTilemap, transform.position);
        if (tile is null) return;
        
        var playerPosition = _playerMovementHandler.GetPlayerPosition();
        grassRenderer.transform.position = new Vector3(playerPosition.x + .5f, playerPosition.y + .35f);//accounts for sprite offset
        StartCoroutine(AnimateGrass());
        
        if (repellingPokemon) return;

        var encounterTable = (NormalEncounteArea)tile.table;
        
        var encounterChance = _playerMovementHandler.usingBike ? 1.5f * encounterTable.encounterChance : encounterTable.encounterChance;
    
        var randomNumber = Utility.RandomRange100();
    
        if (randomNumber < encounterChance)
        {
            _playerMovementHandler.RestrictPlayerMovement(MovementRestrictor.Battle);
            _gameUiHandler.RestrictMenuAccessibility(MenuRestrictionEvent.Battle);
            _encounterHandler.TriggerEncounter((NormalEncounteArea)tile.table);
        }
    }
    public static T FindTileAtPosition<T>(Tilemap tilemap,Vector3 triggerPos) where T : TileBase
    {
        var worldPos = triggerPos;
        var cellPos = tilemap.WorldToCell(worldPos);
        return tilemap.GetTile<T>(cellPos);
    }
}

