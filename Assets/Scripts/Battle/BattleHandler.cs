using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UI;

public enum BattleParticipantKey
{
    Player = 0,PlayerPartner = 1,Enemy = 2,EnemyPartner = 3
}
public enum BattleTeam{PlayerTeam,EnemyTeam}
public enum BattleEndState
{
    PlayerRanAway,PokemonRanAway,PokemonWasCaught
    ,PlayerLost,PlayerWon,BattleTerminated,None
}
public enum PlayerTurnUsage
{
    UseItem,SwitchPokemonIn,Fight,None
}
public enum BattleOption
{
Fight,Bag,Party,Run
}
public class BattleHandler : MonoBehaviour, IInjectable
{
    public GameObject battleUI;
    public GameObject movesUI;
    public GameObject optionsUI;
    public GameObject[] battleOptions; 
    public GameObject optionSelector;
    public GameObject moveSelector;
    public GameObject overWorld;
    public Text movePowerPointsText;
    public Text moveTypeText;
    public Text[] availableMovesText;

    private Dictionary<BattleParticipantKey, BattleParticipant> battleParticipants = new();
    [SerializeField]private List<BattleParticipant> currentParticipants = new();
    public IReadOnlyList<BattleParticipant> GetParticipants => currentParticipants;
    [SerializeField]private BattleParticipant[] battleParticipantInstances;
    [SerializeField]private List<TeamEffects> teamEffects = new();
    
    [SerializeField]private List<BattleParticipant> faintQueue = new();
    [SerializeField]private bool handlingFaintEvent;
    /// <summary>
    /// Marks the immediate end of a battle,excluding post-battle proceedings
    /// </summary>
    public bool BattleOver { get; private set; }
    /// <summary>
    /// Marks the [active nature] or [end] of the entire battle state
    /// </summary>
    public bool BattleInProgress{ get; private set; }
    
    public bool isTrainerBattle;
    public bool isDoubleBattle;
    public bool isBattleCompetition;
    public int validParticipantCount;
  
    public BattleEndState battleEndState;
    
    public float participantPositionOffset = 100;
    private Dictionary<BattleOption,bool> _permittedBattleOptions = new();
    
    public BattleType currentBattleType;
    public enum BattlesStyle {Switch=0,Set=1 };
    public BattlesStyle currentBattleStyle;
    public List<BattleParticipant> evolutionQueue;
    private PlayerTurnUsage _previousTurnUsage;

    [Header("Selection Bounce")]
    [SerializeField] private float bounceHeight = 5f;
    [SerializeField] private float bounceSpeed = 8f;
    private readonly Dictionary<BattleParticipant, Coroutine> _bounceRoutines = new();
    
    public event Action OnBattleStarted;
    
    /// <summary>
    /// Used when checking the state of a specific participant after fainting
    /// </summary>
    public event Action<BattleParticipant> OnFaintSequenceComplete;
    public event Action OnBattleEnd;

    public event Action<bool,List<TrainerData>> OnTrainerBattleResult;
    public event Action<bool> OnWildBattleResult;
    public event Action OnSwitchIn;
    public event Action<BattleParticipant> OnSwitchOut;
    public event Action<BattleParticipantKey> OnEnemySelected;
    
    private DialogueHandler _dialogueHandler;
    private TurnBasedCombatHandler _turnBasedCombatHandler;
    private PokemonPartyHandler _playerParty;
    private InputStateHandler _inputStateHandler;
    private GameUiHandler _gameUIHandler;
    private BattleIntro _battleIntroHandler;
    private GameLoadingHandler _gameLoadingHandler;
    private PokemonPartyHandler _pokemonPartyHandler;
    private OverworldActionsHandler _overworldActions;
    private PokemonOperations _pokemonOperations;
    private WildPokemonAiHandler _wildPokemonHandler;
    private AreaManager _areaHandler;
    private PlayerMovementHandler _playerMovementHandler;
    
    
    public void Inject(ServiceContainer container)
    {
        _inputStateHandler = container.Resolve<InputStateHandler>();
        _dialogueHandler = container.Resolve<DialogueHandler>();
        _battleIntroHandler = container.Resolve<BattleIntro>();
        _playerParty = container.Resolve<PokemonPartyHandler>();
        _wildPokemonHandler = container.Resolve<WildPokemonAiHandler>();
        _turnBasedCombatHandler = container.Resolve<TurnBasedCombatHandler>();
        _gameUIHandler = container.Resolve<GameUiHandler>();
        _pokemonPartyHandler = container.Resolve<PokemonPartyHandler>();
        _areaHandler = container.Resolve<AreaManager>();
        _gameLoadingHandler = container.Resolve<GameLoadingHandler>();
        _overworldActions = container.Resolve<OverworldActionsHandler>();
        _playerMovementHandler = container.Resolve<PlayerMovementHandler>();
        _pokemonOperations = container.Resolve<PokemonOperations>();
        
        teamEffects.Add(new TeamEffects(container,BattleTeam.PlayerTeam));
        teamEffects.Add(new TeamEffects(container,BattleTeam.EnemyTeam));
        
        gameObject.SetActive(true);
    }
    public void OnInject()
    {
        battleParticipants.Add(BattleParticipantKey.Player,battleParticipantInstances[0]);
        battleParticipants.Add(BattleParticipantKey.PlayerPartner,battleParticipantInstances[1]);
        battleParticipants.Add(BattleParticipantKey.Enemy,battleParticipantInstances[2]);
        battleParticipants.Add(BattleParticipantKey.EnemyPartner,battleParticipantInstances[3]);
        
        _permittedBattleOptions.Add(BattleOption.Fight,true);
        _permittedBattleOptions.Add(BattleOption.Bag,true);
        _permittedBattleOptions.Add(BattleOption.Party,true);
        _permittedBattleOptions.Add(BattleOption.Run,true);
        
        currentParticipants.AddRange(battleParticipantInstances);
        
        _turnBasedCombatHandler.OnNewTurn += CountValidParticipants;
        _turnBasedCombatHandler.OnTurnsCompleted += ()=>
        {
            SetPlayerTurnUsage(PlayerTurnUsage.None);
        };
    }
    public void SetBattleOptionPermission(BattleOption option, bool access)
    {
        _permittedBattleOptions[option] = access;
    }
    public TeamEffects GetTeam(BattleParticipantKey participantKey)
    {
        switch (participantKey)
        {
            case BattleParticipantKey.Player:
            case BattleParticipantKey.PlayerPartner:
                return teamEffects[0];
            case BattleParticipantKey.Enemy:
            case BattleParticipantKey.EnemyPartner:
                return teamEffects[1];
            default:  return teamEffects[0];
        }
    }
    public IEnumerator AwaitBattleCompletion()
    {
        yield return new WaitUntil(() => !BattleInProgress);
    }
    public BattleParticipant GetParticipant(BattleParticipantKey participantKey)
    {
        return battleParticipants[participantKey];
    }
    public BattleParticipant GetCurrentParticipant()
    {
        return currentParticipants[_turnBasedCombatHandler.CurrentTurnIndex];
    }
    public void SetBattleStyle(int settingIndex)
    {
        currentBattleStyle = settingIndex switch
        {
            0 => BattlesStyle.Switch,
            1 => BattlesStyle.Set,
            _ => BattlesStyle.Switch
        };
    }

    public void EnableBattleMessage(InputState currentState)
    {
        if (currentState.stateName == InputStateName.PokemonBattleOptions)
        {
            _dialogueHandler.DisplaySpecific("What will you do?",DialogType.BattleDisplayMessage);
        }
    }
    private void AllowEnemySelection(int currentMoveIndex)
    {
        var currentPlayerParticipant = GetCurrentParticipant();
        if (!isDoubleBattle)
        {
            //if single battle, auto aim at enemy
            ExecutePlayersMove(currentMoveIndex,BattleParticipantKey.Enemy);
            return;
        }

        var currentMove = currentPlayerParticipant.Pokemon.moveSet[currentMoveIndex];
        if (currentMove.isSelfTargeted || currentMove.isMultiTarget)
        {
            //then the enemy targeted doesn't matter so select any active one
            var currentPlayerEnemy = currentParticipants.First(a => a.isActive && !a.isPlayer);
            ExecutePlayersMove(currentMoveIndex,currentPlayerEnemy.participantKey);
            return;
        }

        BattleParticipantKey currentEnemyKey = BattleParticipantKey.Enemy;
        OnEnemySelected += ChangeSelectedEnemy;
        void ChangeSelectedEnemy(BattleParticipantKey newKey)
        {
            currentEnemyKey = newKey;
        }
        
        var enemySelectables = new List<SelectableUI>
        {
            new(GetParticipant(BattleParticipantKey.Enemy).pokemonImage.gameObject,
                () => ExecutePlayersMove(currentMoveIndex, currentEnemyKey)
                , true),
            new (GetParticipant(BattleParticipantKey.EnemyPartner).pokemonImage.gameObject, 
                () => ExecutePlayersMove(currentMoveIndex,currentEnemyKey)
                ,true)
        };
        
        _inputStateHandler.ChangeInputState(new (InputStateName.PokemonBattleEnemySelection
            ,InputStateGroup.PokemonBattle,
            stateDirection:InputDirection.Horizontal, selectableUis:enemySelectables, selecting:true
            ,onExit:ResetEnemySelection,onClose:ResetEnemySelection));
    }

    private void ResetEnemySelection()
    {
        OnEnemySelected = null;
        ResetEnemyColor();
        //stop bouncing the highlighted target, the acting player's own bounce is left alone
        var acting = GetCurrentParticipant();
        foreach (var bouncing in _bounceRoutines.Keys.Where(p => p != acting).ToList())
        {
            StopBounce(bouncing);
        }
    }

    /// <summary>
    /// Bounces the acting player's UI while they choose a turn usage / move,
    /// and hands over to the highlighted target once enemy selection begins
    /// </summary>
    private void UpdateSelectionBounce(InputState newState)
    {
        if (BattleOver) return;
        switch (newState.stateName)
        {
            case InputStateName.PokemonBattleOptions:
            case InputStateName.PokemonBattleMoveSelection:
                BounceOnly(GetCurrentParticipant());
                break;
            case InputStateName.PokemonBattleEnemySelection:
                //SelectEnemy starts the target's bounce, the acting player stops here
                StopBounce(GetCurrentParticipant());
                break;
            case InputStateName.BattleDialoguePlaceHolder:
            case InputStateName.PlaceHolder:
                StopAllBounces();
                break;
        }
    }
    private void BounceOnly(BattleParticipant target)
    {
        foreach (var other in _bounceRoutines.Keys.Where(p => p != target).ToList())
        {
            StopBounce(other);
        }
        if (target == null || _bounceRoutines.ContainsKey(target)) return;
        _bounceRoutines[target] = StartCoroutine(BounceUi(target));
    }
    private void StopBounce(BattleParticipant participant)
    {
        if (participant == null || !_bounceRoutines.Remove(participant, out var routine)) return;
        StopCoroutine(routine);
        participant.ResetUiPosition();
    }
    private void StopAllBounces()
    {
        foreach (var participant in _bounceRoutines.Keys.ToList())
        {
            StopBounce(participant);
        }
    }
    private IEnumerator BounceUi(BattleParticipant participant)
    {
        var rect = participant.participantUI.GetComponent<RectTransform>();
        var restPosition = rect.anchoredPosition;
        var startTime = Time.unscaledTime;
        while (true)
        {
            var offset = Mathf.Abs(Mathf.Sin((Time.unscaledTime - startTime) * bounceSpeed)) * bounceHeight;
            rect.anchoredPosition = new Vector2(restPosition.x, restPosition.y + offset);
            yield return null;
        }
    }
    private void ExecutePlayersMove(int currentMoveIndex, BattleParticipantKey enemyKey)
    {//selecting enemy only happens in double battle
        StopAllBounces();
        var currentPlayerParticipant = GetCurrentParticipant();
        GetParticipant(enemyKey).pokemonImage.color = Color.HSVToRGB(0,0,100);
        UseMove(currentPlayerParticipant.Pokemon.moveSet[currentMoveIndex], currentPlayerParticipant,enemyKey); 
    }

    public void ResetEnemyColor()
    {
        foreach (var participant in currentParticipants)
        {
            participant.pokemonImage.color = Color.HSVToRGB(0,0,100);
        }
    }
    public void SelectEnemy(int indexChange,BattleParticipantKey previousKey = BattleParticipantKey.Enemy)
    {
        var partner= GetCurrentParticipant().GetPartner(); 
        //can attack partner and enemies
        var expectedTargets = new [] {partner.participantKey
            ,BattleParticipantKey.Enemy
            ,BattleParticipantKey.EnemyPartner};
        
        var validTargets = expectedTargets.Where(key => battleParticipants[key].isActive).ToArray();
        
        var currentTargetIndex = Array.IndexOf(validTargets,previousKey);
        if (currentTargetIndex < 0)
        {
            //the previous/default target isn't selectable (e.g. that enemy already fainted), so start on the
            //first enemy that is still active instead of falling back to the partner at index 0
            currentTargetIndex = Array.FindIndex(validTargets,
                key => key is BattleParticipantKey.Enemy or BattleParticipantKey.EnemyPartner);
        }
        
        var choiceIndex = Mathf.Clamp(currentTargetIndex + indexChange,0,validTargets.Length-1);
        
        var currentEnemyIndex = validTargets[choiceIndex];
        battleParticipants[currentEnemyIndex].pokemonImage.color = Color.HSVToRGB(17,96,54);
        BounceOnly(battleParticipants[currentEnemyIndex]);
        
        OnEnemySelected?.Invoke(currentEnemyIndex);
    }
    public void SetupOptionsAfterTurnReset(InputState removedState)
    {
        if (removedState.stateName != InputStateName.PokemonBattleOptions) return;
        _inputStateHandler.OnStateRemoved -= SetupOptionsAfterTurnReset;
        if (BattleOver) return;// this removal is the end-of-battle cleanup, don't rebuild
        SetupOptionsInput();
    }
    private void SetupOptionsInput()
    {
        var battleOptionSelectables = new List<SelectableUI>
        {
            new(battleOptions[0],
                LoadMoveInputAndText,
                _permittedBattleOptions[BattleOption.Fight]),
            new(battleOptions[1], 
                ()=> RemoveBattleTextAndInvoke(_gameUIHandler.ValidateBagView),
                _permittedBattleOptions[BattleOption.Bag]),
            new(battleOptions[2], 
                () => RemoveBattleTextAndInvoke(()=>_gameUIHandler.ViewPokemonParty(PartyUsage.General)),
                _permittedBattleOptions[BattleOption.Party]),
            new(battleOptions[3], 
                () => StartCoroutine(RunAway()),
                _permittedBattleOptions[BattleOption.Run])
        };
        
        _inputStateHandler.ChangeInputState(new (InputStateName.PokemonBattleOptions
            , InputStateGroup.PokemonBattle, false,
            optionsUI, InputDirection.Grid, battleOptionSelectables,
            optionSelector,true,true
            ,onExit:_turnBasedCombatHandler.RemoveTurn, updateExit:ConditionsForExit));
        return;
        void RemoveBattleTextAndInvoke(Action callBack)
        {
            _dialogueHandler.DisplaySpecific(string.Empty,DialogType.BattleDisplayMessage);
            callBack.Invoke();
        }
    }
    private void HideOptionsDuringDialogue(InputState newState)
    {
        if (newState.stateName == InputStateName.BattleDialoguePlaceHolder)
        {
            optionsUI.SetActive(false);
        }
    }
    private bool ConditionsForExit()
    {
        //Check if player can reset their move selection
        return isDoubleBattle && _turnBasedCombatHandler.CurrentTurnIndex > 0
                              //if irreversible turn usage occured, cant remove turn
                              && _previousTurnUsage == PlayerTurnUsage.Fight
                              //if partner is semi-invulnerable, cant remove turn
                              && !currentParticipants[_turnBasedCombatHandler.CurrentTurnIndex - 1]
                                  .isSemiInvulnerable
                              //if partner is cooling down, cant remove turn
                              && !currentParticipants[_turnBasedCombatHandler.CurrentTurnIndex - 1]
                                  .currentCoolDown.isCoolingDown;
    }
    public void SetPlayerTurnUsage(PlayerTurnUsage usage)
    {
        _previousTurnUsage = usage;
    }
    
    private IEnumerator SetValidParticipants()
    {
        validParticipantCount = 0;
        foreach (var participant in currentParticipants)
        {
            if(!participant.activeForBattle)continue;
            
            if (participant.Pokemon is {hp: > 0})
            {
                validParticipantCount++;
                SetParticipantName(participant, participant.Pokemon);
                ActivateParticipantState(participant,true);
                yield return null;
            }
        }
    }
    
    private IEnumerator SetupBattleSequence(Biome biome)
    {
        foreach (var participant in currentParticipants)
        {
            var pos = participant.pokemonImage.rectTransform.anchoredPosition;
            var horizontalShift = participant.isPlayer
                ? pos.x - (isDoubleBattle ? 0 : participantPositionOffset)
                : pos.x + (isDoubleBattle ? 0 : participantPositionOffset);
            participant.pokemonImage.rectTransform.anchoredPosition = new Vector2(horizontalShift, pos.y);
        }

        _battleIntroHandler.currentBiome = biome;
        _battleIntroHandler.SetPlatformSprite();
        //load visuals based on area
        overWorld.SetActive(false);
        battleUI.SetActive(true);
        BattleInProgress = true;
        _gameUIHandler.RemoveColorScreen();
        
        if(isTrainerBattle)
            yield return StartCoroutine(_battleIntroHandler.PlayTrainerIntroSequence());
        else
            yield return StartCoroutine(_battleIntroHandler.PlayWildIntroSequence());
        
        _gameLoadingHandler.playerData.playerPosition = _playerMovementHandler.GetPlayerPosition();
        _inputStateHandler.OnStateChanged += EnableBattleMessage;
        _inputStateHandler.OnStateChanged -= UpdateSelectionBounce;
        _inputStateHandler.OnStateChanged += UpdateSelectionBounce;
        _inputStateHandler.OnStateLoaded -= HideOptionsDuringDialogue;
        _inputStateHandler.OnStateLoaded += HideOptionsDuringDialogue;
        
        SetupOptionsInput();
        _inputStateHandler.ResetSpecificUi(InputStateName.PlaceHolder);
        OnBattleStarted?.Invoke();
        _turnBasedCombatHandler.StartFreshTurn();
    }
    /// <summary>
    /// Start trainer battle without waiting on the routine
    /// </summary>
    public void StartBattle(TrainerData data)
    {
        StartCoroutine(SetBattleTypeAndStart(data));
    }
    public IEnumerator SetBattleTypeAndStart(TrainerData data)
    {
        _playerMovementHandler.RestrictPlayerMovement(MovementRestrictor.Battle);
        _pokemonPartyHandler.SortByFainted();
        currentBattleType = data.battleType;
        switch (data.battleType)
        {
            case BattleType.Single:
                yield return StartCoroutine(StartSingleBattle(data));
                break;
            case BattleType.SingleDouble:
                yield return StartCoroutine(StartSingleDoubleBattle(data));
                break;
        }
    }
    private IEnumerator DisplayTrainerMessage(string message)
    {
        _inputStateHandler.AddPlaceHolderState();
        _dialogueHandler.DisplayDetails(message,false);
        yield return _dialogueHandler.WaitForDialogueCompletion();
        yield return new WaitForSecondsRealtime(1f);
        _dialogueHandler.EndDialogue();
    }

    public void StartWildBattle(Pokemon enemy,Biome biome)
    {
        StartCoroutine(ProcessWildBattle(enemy,biome));
    }
    public IEnumerator ProcessWildBattle(Pokemon enemy,Biome biome)
    {
        SoundManager.PushMusic(MusicId.BattleWild);
        StartCoroutine(_gameUIHandler.FadeInBlackScreen());
        _pokemonPartyHandler.SortByFainted();
        
        isTrainerBattle = false;
        isDoubleBattle = false;
        var player = GetParticipant(BattleParticipantKey.Player);
        var wildPokemon = GetParticipant(BattleParticipantKey.Enemy);
        player.activeForBattle = true;
        wildPokemon.activeForBattle = true;
        
        //set initial pokemon and enemy for player
        player.ReceivePokemon(_pokemonPartyHandler.Party[0]);
        player.currentEnemies.Add(wildPokemon);      
        //setup wild pokemon enemy AI 
        wildPokemon.ReceivePokemon(enemy);
        wildPokemon.currentEnemies.Add(player);
        _wildPokemonHandler.participant = wildPokemon;
        wildPokemon.AddToExpList(player.Pokemon);
        //setup battle
        yield return SetValidParticipants();
        yield return new WaitForSecondsRealtime(0.55f);
        StartCoroutine(SetupBattleSequence(biome));
    }
    private IEnumerator StartSingleBattle(TrainerData trainerData) //single trainer battle
    {
        SoundManager.PushMusic(MusicId.BattleTrainer);
        yield return DisplayTrainerMessage(trainerData.battleIntroMessage);
        isTrainerBattle = true;
        isDoubleBattle = false; 
        var player = GetParticipant(BattleParticipantKey.Player);
        var enemy = GetParticipant(BattleParticipantKey.Enemy);
        player.activeForBattle = true;
        enemy.activeForBattle = true;
        
        //set initial pokemon and enemy for player
        player.ReceivePokemon(_pokemonPartyHandler.Party[0]);
        player.currentEnemies.Add(enemy);
        //setup enemy AI
        enemy.currentEnemies.Add(player);

        StartCoroutine(_gameUIHandler.FadeInBlackScreen());
        yield return enemy.SetupEnemyAi(trainerData);
        
        enemy.ReceivePokemon(enemy.pokemonTrainerAI.TrainerParty[0]);
        enemy.AddToExpList(player.Pokemon);
        //setup battle
        yield return SetValidParticipants();
        StartCoroutine(SetupBattleSequence(enemy.pokemonTrainerAI.trainerData.trainerLocationData.biome));
    }

    private IEnumerator StartSingleDoubleBattle(TrainerData trainerData) //1v1 double battle
    {
        SoundManager.PushMusic(MusicId.BattleTrainer);
        yield return DisplayTrainerMessage(trainerData.battleIntroMessage);
        isTrainerBattle = true;
        isDoubleBattle = true; 
        var alivePartyPokemon = _pokemonPartyHandler.GetLivingPokemonCount();
        var playerPartnerAvailable = alivePartyPokemon > 1;
        
        var player =GetParticipant(BattleParticipantKey.Player);
        player.activeForBattle = true;
        var playerPartner = GetParticipant(BattleParticipantKey.PlayerPartner);
        playerPartner.activeForBattle = playerPartnerAvailable;
        
        var enemy = GetParticipant(BattleParticipantKey.Enemy);
        enemy.activeForBattle = true;
        var enemyPartner = GetParticipant(BattleParticipantKey.EnemyPartner);
        enemyPartner.activeForBattle = true;
        
        //set initial pokemon for player
        player.ReceivePokemon(_pokemonPartyHandler.Party[0]);
        if(playerPartner.activeForBattle)
        {
            playerPartner.ReceivePokemon(_pokemonPartyHandler.Party[1]);
        }
        
        //setup trainer ai for enemy participants
        StartCoroutine(_gameUIHandler.FadeInBlackScreen());
        yield return enemy.SetupEnemyAi(trainerData,enemyPartner);
        
        //set initial pokemon for enemies
        enemy.ReceivePokemon(enemy.pokemonTrainerAI.TrainerParty[0]);
        enemyPartner.ReceivePokemon(enemy.pokemonTrainerAI.TrainerParty[1]);
        
        //set enemies of all participants
        SetupEnemies(GetParticipant(BattleParticipantKey.Enemy),
            GetParticipant(BattleParticipantKey.Player));
        SetupEnemies(GetParticipant(BattleParticipantKey.EnemyPartner),
            GetParticipant(BattleParticipantKey.PlayerPartner));
        
        //add player's pokemon to get exp from all current enemies
        foreach (var enemyParticipant in player.currentEnemies)//player and partner have same enemies
        {
            enemyParticipant.AddToExpList(player.Pokemon);
            if(playerPartner.activeForBattle) enemyParticipant.AddToExpList(playerPartner.Pokemon);
        }
        //setup battle
        yield return SetValidParticipants();
        StartCoroutine(SetupBattleSequence(enemy.pokemonTrainerAI.trainerData.trainerLocationData.biome));
        yield break;
        void SetupEnemies(BattleParticipant currentEnemy,BattleParticipant currentPlayerParticipant)
        {
            player.currentEnemies.Add(currentEnemy);
            if(playerPartner.activeForBattle) playerPartner.currentEnemies.Add(currentEnemy);
            
            if(!currentPlayerParticipant.activeForBattle) return;
            
            enemy.currentEnemies.Add(currentPlayerParticipant);
            enemyPartner.currentEnemies.Add(currentPlayerParticipant);
        }
    }

    public IEnumerator SetupParticipantAfterSwitch(BattleParticipant participant,Pokemon newPokemon,bool displayMessage=true)
    {
        OnSwitchOut?.Invoke(participant);
        
        participant.isPlayer = participant.participantKey is BattleParticipantKey.Player
            or BattleParticipantKey.PlayerPartner;

        SetParticipantName(participant, newPokemon);

        participant.ReceivePokemon(newPokemon);
        if (participant.isPlayer)
        {
            if(displayMessage)
            {
                _dialogueHandler.DisplayBattleInfo(_gameLoadingHandler.playerData.playerName
                                                   + " sent out " + newPokemon.pokemonDisplayName);
            }
            
            //add enemies to exp list of new player pokemon
            foreach (var enemyParticipant in participant.currentEnemies)
            {
                enemyParticipant.AddToExpList(participant.Pokemon);
            }
        }
        else
        {
            if(displayMessage)
            {
                _dialogueHandler.DisplayBattleInfo(participant.pokemonTrainerAI.trainerData.trainerName
                                                   + " sent out " + newPokemon.pokemonDisplayName);
            }
            //add player participants to get exp from switched in enemy
            foreach (var playerParticipant in participant.currentEnemies)
            {
                participant.AddToExpList(playerParticipant.Pokemon);
            }
        }
        
        //setup participant for battle
        ActivateParticipantState(participant, false);
        CountValidParticipants();
        OnSwitchIn?.Invoke();
        yield return null;
    }

    private void SetParticipantName(BattleParticipant participant,Pokemon newPokemon)
    {
        if (participant.isPlayer)
        {
            newPokemon.pokemonDisplayName = newPokemon.nickName;
        }
        else
        {
            newPokemon.pokemonDisplayName = "Foe " + newPokemon.pokemonName;
        }
    }
    private void ActivateParticipantState(BattleParticipant participant,bool initialCall)
    {
        participant.statData.SaveActualStats();
        participant.ActivateParticipant(initialCall);
        participant.abilityHandler.SetAbilityMethod();
        participant.heldItemHandler.SetHeldItemEffect();
    }
    
    public void CountValidParticipants()
    {
        validParticipantCount = currentParticipants.Count(p=>p.isActive);
    }
    
    public IEnumerator ReviveParticipant(BattleParticipant participant)
    {
        _inputStateHandler.AddPlaceHolderState();
        yield return _battleIntroHandler.DisplayPokemonRevival(participant, participant.Pokemon);
        participant.awaitingRevival = false;
        _inputStateHandler.ResetSpecificUi(InputStateName.PlaceHolder);
    }
    
    /// <summary>
    /// Return list of active participants with
    /// pokemon (hp > 0)
    /// </summary>
    public List<BattleParticipant> GetValidParticipants()
    {
        var validList = new List<BattleParticipant>();
        foreach (var participant in currentParticipants)
        {
            if (participant.isActive)
            {
                if (participant.Pokemon is{ hp:>0 })
                {
                    validList.Add(participant);
                }
            }
        }
        return validList;
    }
    
    /// <summary>
    /// A move is usable if it has PP left, or if the user holds a Leppa berry
    /// that UseMove will spend to refill it.
    /// </summary>
    public bool CanUseMove(Move move, BattleParticipant user)
    {
        if (move.powerpoints > 0) return true;

        return user.Pokemon.hasItem
               && user.Pokemon.heldItem.itemName == NameDB.GetItem(ItemName.LeppaBerry);
    }
   
    public void LoadMoveInputAndText()
    {
        var currentPlayerParticipant = GetCurrentParticipant();

        //a Leppa berry counts as available PP, only struggle when nothing can be used
        bool noUsableMoves = !currentPlayerParticipant.Pokemon.moveSet
            .Any(m => CanUseMove(m, currentPlayerParticipant));
        if (noUsableMoves)
        {
            _turnBasedCombatHandler.SaveStruggleTurn(currentPlayerParticipant);
            return;
        }

        if (currentPlayerParticipant.currentMoveLock.moveLocked)
        {
            var lockedMove = currentPlayerParticipant.currentMoveLock.moveToLock;
            var moveIndex = currentPlayerParticipant.Pokemon.moveSet
                .FindIndex(m => m.moveName == lockedMove);

            //the lock holds the player to this one move, so if it has no PP left and no Leppa
            //berry can refill it, the player has nothing to pick and must struggle, otherwise
            //UseMove would silently save no turn and the turn order would stall
            var lockedMoveInSet = currentPlayerParticipant.Pokemon.moveSet[moveIndex];
            if (!CanUseMove(lockedMoveInSet, currentPlayerParticipant))
            {
                _turnBasedCombatHandler.SaveStruggleTurn(currentPlayerParticipant);
                return;
            }

            AllowEnemySelection(moveIndex);
            return;
        }

        SelectMove(0); //visual purposes

        var moveSelectables = new List<SelectableUI>();
        for (var i = 0; i < currentPlayerParticipant.Pokemon.moveSet.Count; i++)
        {
            availableMovesText[i].text = currentPlayerParticipant.Pokemon.moveSet[i].moveName;
            var moveIndex = i;
            moveSelectables.Add(new(availableMovesText[i].gameObject, () =>
            {
                //a 0 PP move with no berry would reach UseMove and silently save no turn,
                //leaving the player stuck on the menu, so don't let it be selected
                var selected = currentPlayerParticipant.Pokemon.moveSet[moveIndex];
                if (!CanUseMove(selected, currentPlayerParticipant)) return;
                AllowEnemySelection(moveIndex);
            }, true));
        }

        _inputStateHandler.ChangeInputState(new(InputStateName.PokemonBattleMoveSelection
            , InputStateGroup.PokemonBattle, false,
            movesUI, InputDirection.Grid, moveSelectables,
            moveSelector, true, true, ResetMoveUsability, ResetMoveUsability));

        for (var i = currentPlayerParticipant.Pokemon.moveSet.Count; i < 4; i++)
        {
            //only show available moves
            availableMovesText[i].text = "";
        }
        return;
        void ResetMoveUsability()
        {
            movesUI.SetActive(false);
        }
    }
    
    public void UseMove(Move move,BattleParticipant user, BattleParticipantKey enemyKey)
    {
        if (move.powerpoints == 0)
        {
            var leppaBerry = NameDB.GetItem(ItemName.LeppaBerry);
            var canRefill = user.Pokemon.hasItem
                            && user.Pokemon.heldItem.itemName == leppaBerry;
            if (!canRefill)
            {
                //no turn gets saved
                Debug.LogWarning($"{user.Pokemon.pokemonDisplayName} tried to use {move.moveName} with 0 PP");
                return;
            }

            move.powerpoints = 10;
            user.Pokemon.RemoveHeldItem();
            _dialogueHandler.DisplayBattleInfo($"{user.Pokemon.pokemonDisplayName}'s Leppa berry restored Powerpoints");
        }

        
        move.powerpoints--;

        Turn currentTurn = new Turn(TurnUsage.Attack, move, user.participantKey
            , enemyKey
            , user.Pokemon.pokemonID
            , GetParticipant(enemyKey).Pokemon.pokemonID);
        _turnBasedCombatHandler.SaveTurn(currentTurn);
    }

    public void SelectMove(int moveIndex)
    {
        var currentPlayerParticipant = GetCurrentParticipant();
        var currentMove = currentPlayerParticipant.Pokemon.moveSet[moveIndex];
        movePowerPointsText.text = "PP: " + currentMove.powerpoints+ "/" + currentMove.maxPowerpoints;
        movePowerPointsText.color = currentMove.powerpoints == 0? Color.red : Color.black;
        moveTypeText.text = currentMove.type.GetTypeName;
    }
    public float PrizeMoneyModifier(List<BattleParticipant> participants)
    {
        var playerParticipants = participants
            .Where(p => p.isActive && p.isPlayer).ToList();
        foreach(var participant in playerParticipants)
        {
            if (!participant.Pokemon.hasItem)continue;
            
            var heldItem = participant.Pokemon.heldItem;
            if (heldItem.itemType != ItemType.GainMoney)continue;
            
            var moneyBonus = heldItem.GetDynamicModule<EffectValueInfo>().effectValue;
            return moneyBonus;
        }
        return 1f;
    }

    public bool HasFaintedParticipant(BattleParticipant participant)
    {
        if (faintQueue.Any(p => p.participantKey == participant.participantKey))
        {
            Debug.LogWarning("duplicate faint detected");
            return true;
        }
        return false;
    }
    public void AddFaintedParticipant(BattleParticipant participant)
    {
        faintQueue.Add(participant);
        if(!handlingFaintEvent)
        {
            StartCoroutine(FaintSequence());
        }
    }
    public IEnumerator AwaitFaintQueue()
    {
        yield return new WaitUntil(() => faintQueue.Count == 0);
    }
    private IEnumerator FaintSequence()
    {
        handlingFaintEvent = true;
        while (faintQueue.Count > 0)
        {
            StopAllBounces();
            var faintedParticipant = faintQueue[0];
            faintedParticipant.BeginFaintEvent();
            
            _dialogueHandler.DisplayBattleInfo(faintedParticipant.Pokemon.pokemonDisplayName + " fainted!");
            var pkmImageRect = faintedParticipant.pokemonImage.rectTransform;
            var rectHeight = pkmImageRect.rect.height;
            var target = new Vector2(pkmImageRect.anchoredPosition.x, pkmImageRect.anchoredPosition.y-rectHeight);
            yield return _dialogueHandler.AwaitAllDialogue();
            
            SoundManager.Play(SfxId.Faint);
            StartCoroutine(BattleVisuals.SlideRect(pkmImageRect, pkmImageRect.anchoredPosition, target, 300f));
            
            var participantUIRect = faintedParticipant.participantUI.GetComponent<RectTransform>(); 
            var targetForUI = new Vector2(
                participantUIRect.anchoredPosition.x,
                participantUIRect.anchoredPosition.y - BattleVisuals.OutOfViewFaintDistance);
            
            yield return StartCoroutine(BattleVisuals.SlideRect(participantUIRect,participantUIRect.anchoredPosition, targetForUI, 900f));
            
            if (!faintedParticipant.isPlayer)
            {
                yield return new WaitForSeconds(0.05f);
                faintedParticipant.participantUI.SetActive(false);
                yield return new WaitForSeconds(0.25f);
                faintedParticipant.pokemonImage.color = new Color(0, 0, 0, 0);
            }
            
            yield return faintedParticipant.HandleFaintLogic();
            
            OnFaintSequenceComplete?.Invoke(faintedParticipant);
            
            if (!BattleOver)
            {   
                //new participant has been switched in
                faintedParticipant.ResetUiPosition();
                if(faintedParticipant.isActive)
                {
                    faintedParticipant.participantUI.SetActive(true);
                    pkmImageRect.anchoredPosition =
                        new Vector2(pkmImageRect.anchoredPosition.x, pkmImageRect.anchoredPosition.y + rectHeight);
              
                    if (!faintedParticipant.isPlayer)
                    {
                        faintedParticipant.pokemonImage.color = Color.white;
                        yield return _battleIntroHandler.PokemonIntroAnimation(faintedParticipant);
                    }
                }
            }
            
            faintQueue.RemoveAt(0);
            yield return null;
        }
        handlingFaintEvent = false;
    }

    public void EndBattle(BattleEndState state,Pokemon lastDefeatedOpponent = null)
    {
        if (BattleOver) return;
        battleEndState = state;
        BattleOver = true;
        StartCoroutine(ProcessBattleEnd());
        return;
        IEnumerator ProcessBattleEnd()
        {
            yield return _dialogueHandler.AwaitAllDialogue();
            _inputStateHandler.OnStateChanged -= EnableBattleMessage;
            _inputStateHandler.OnStateChanged -= UpdateSelectionBounce;
            StopAllBounces();
            _inputStateHandler.AddPlaceHolderState();
            var playerData = _gameLoadingHandler.playerData;
            var playerName = playerData.playerName;
            string wildPokemonName = "";
            if (!isTrainerBattle)
            {
                wildPokemonName = _wildPokemonHandler.participant.Pokemon.pokemonDisplayName;
            }
            
            switch (battleEndState)
            {
                case BattleEndState.BattleTerminated:
                    _dialogueHandler.DisplayBattleInfo("the battle ended");
                    break;
                case BattleEndState.PlayerRanAway:
                    SoundManager.Play(SfxId.Flee);
                    _dialogueHandler.DisplayBattleInfo(playerName + " ran away");
                    break;
                case BattleEndState.PlayerWon:
                    foreach (var participant in evolutionQueue)
                    {
                        if (participant.isActive)
                        {
                            yield return _pokemonOperations.HandlePokemonEvolution(participant.pokemonState.pokemon);
                        }
                    }
                    evolutionQueue.Clear();
                    if (isTrainerBattle)
                    {
                        if (lastDefeatedOpponent is null)
                        {
                            Debug.LogError("Trainer battle victory requires EndBattle() call to pass last opponent");
                        }
                        
                        SoundManager.PlayMusic(MusicId.VictoryTrainer);
                        var anyEnemy = GetParticipant(BattleParticipantKey.Player)
                            .currentEnemies[0].pokemonTrainerAI.trainerData;
                        
                        var baseMoneyPayout = anyEnemy.baseMoneyPayout;
                        
                        _dialogueHandler.DisplayBattleInfo(playerName + " defeated " + anyEnemy.trainerName);
                        
                        yield return _battleIntroHandler.ShowEnemiesAfterBattle();
                        _dialogueHandler.DisplayBattleInfo(anyEnemy.battleLossMessage);
                        
                        var moneyGained = baseMoneyPayout * lastDefeatedOpponent?.currentLevel * PrizeMoneyModifier(currentParticipants) ?? 0;
                        playerData.playerMoney += (int)math.floor(moneyGained);
                        if(moneyGained>0)
                        {
                            _dialogueHandler.DisplayBattleInfo(playerName + " received P" + moneyGained);
                        }
                    }
                    else
                    {
                        SoundManager.PlayMusic(MusicId.VictoryWild);
                        _dialogueHandler.DisplayBattleInfo(playerName + " defeated " + wildPokemonName);
                    }
                    break;
                case BattleEndState.PokemonWasCaught:
                    break;
                case BattleEndState.PlayerLost:
                    if (isTrainerBattle)
                    {
                        var enemy =  GetParticipant(BattleParticipantKey.Player).currentEnemies[0];
                        
                        var baseMoneyPayout = enemy.pokemonTrainerAI.trainerData.baseMoneyPayout;
                        
                        var playersLastParticipant = currentParticipants.First(p => p.isActive && p.isPlayer);
                        
                        var victoriousOpponent = playersLastParticipant.currentEnemies
                            .First(p=>p.isActive).Pokemon;
                       
                        var moneyLost = baseMoneyPayout * playerData.numBadges * victoriousOpponent.currentLevel;
                        playerData.playerMoney = Mathf.Clamp(playerData.playerMoney - moneyLost,0,playerData.playerMoney);
                    }
                    else
                    {
                        var highestLevelOfParty = _pokemonPartyHandler.Party
                            .OrderByDescending(p => p.currentLevel)
                            .First().currentLevel;
                        var moneyLost = 100 * highestLevelOfParty;
                        playerData.playerMoney = Mathf.Clamp(playerData.playerMoney - moneyLost,0,playerData.playerMoney);
                    }
                    _dialogueHandler.DisplayBattleInfo("All your pokemon have fainted");
                    break;
                case BattleEndState.PokemonRanAway:
                    SoundManager.Play(SfxId.Flee);
                    _dialogueHandler.DisplayBattleInfo(wildPokemonName+" ran away");
                    break;
            }
            
            yield return _dialogueHandler.AwaitAllDialogue();
            _dialogueHandler.EndDialogue();
            _inputStateHandler.OnStateRemoved -= SetupOptionsAfterTurnReset;
            _inputStateHandler.OnStateLoaded -= HideOptionsDuringDialogue;
            _inputStateHandler.ResetGroupUi(InputStateGroup.PokemonBattle);
            yield return _battleIntroHandler.BlackFade();
            yield return ResetUiAfterBattle();
            if(_overworldActions.fishing)
            {
                _overworldActions.EndFishing();
            }
            else
            {
                _playerMovementHandler.AllowPlayerMovement(MovementRestrictor.Battle,0.15f);
            }
        }
    }

    private IEnumerator ResetUiAfterBattle()
    {
        StopAllBounces();
        
        OnBattleEnd?.Invoke();
        _dialogueHandler.EndDialogue();
        _inputStateHandler.ResetSpecificUi(InputStateName.PlaceHolder);

        SetPlayerTurnUsage(PlayerTurnUsage.None);

        SetBattleOptionPermission(BattleOption.Fight, true);
        SetBattleOptionPermission(BattleOption.Bag, true);
        SetBattleOptionPermission(BattleOption.Party, true);
        SetBattleOptionPermission(BattleOption.Run, true);

        battleUI.SetActive(false);
        optionsUI.SetActive(false);

        if (isTrainerBattle)
        {
            OnTrainerBattleResult?.Invoke(battleEndState == BattleEndState.PlayerWon,
                currentParticipants.Where(p => !p.isPlayer && p.activeForBattle)
                    .Select(p => p.pokemonTrainerAI.trainerData).ToList());
        }
        else
        {
            OnWildBattleResult?.Invoke(battleEndState == BattleEndState.PlayerWon);
        }

        foreach (var participant in currentParticipants)
        {
            participant.ResetImagePosition();
            participant.expReceivers.Clear();
            participant.pokemonImage.color = Color.white;

            if (participant.activeForBattle)
            {
                participant.DeactivateParticipant();
                participant.ResetParticipantState();
                participant.DeactivateUI();
                participant.RemovePokemon();
                participant.pokemonTrainerAI = null;
            }
            
            participant.awaitingRevival = false;
            participant.activeForBattle = false;
        }

        foreach (var team in teamEffects)
        {
            team.ClearEffects();
        }

        _battleIntroHandler.ResetParticipantIntroImages();

        SoundManager.PopMusicWhenFinished();
        
        _gameUIHandler.AllowMenuAccessibility(MenuRestrictionEvent.Battle);
        
        overWorld.SetActive(true);
        
        if (!isBattleCompetition)
        {
            //Post-battle state is handled normally
            if (battleEndState == BattleEndState.PlayerLost)
            {
                _playerParty.HealPartyPokemon();
                if (_areaHandler.blockTeleports)
                {
                    _dialogueHandler.DisplayDetails("You have been revived to continue the objective");
                    _areaHandler.SwitchToArea(_gameLoadingHandler.playerData.location);
                }
                else
                {
                    _areaHandler.TeleportToArea(AreaName.PokeCenter);
                }
            }
            else
            {
                _areaHandler.SwitchToArea(_gameLoadingHandler.playerData.location);
            }
        }
        
        BattleInProgress = false;
        BattleOver = false;
        battleEndState = BattleEndState.None;
        yield return new WaitForSeconds(1f);
    }
    private IEnumerator RunAway() 
    {
        var currentPlayerParticipant = GetCurrentParticipant();
        if(!currentPlayerParticipant.canEscape)
        {
            _dialogueHandler.DisplayBattleInfo(currentPlayerParticipant.Pokemon.pokemonDisplayName + " is trapped");
        }
        else
        {
            if (isTrainerBattle)
            {
                _dialogueHandler.DisplayBattleInfo("Can't run away from trainer battle");
                yield return FailEscape();
            }
            else
            { 
                int random = Utility.RandomRange10();
                var playerLevel =  GetParticipant(BattleParticipantKey.Player).Pokemon.currentLevel;
                var enemyLevel =  GetParticipant(BattleParticipantKey.Player).currentEnemies[0].Pokemon.currentLevel;
                
                if (playerLevel < enemyLevel)
                {
                    //lower chance if weaker
                    random --;
                }
                if (random < 5)
                {
                    EndBattle(BattleEndState.PlayerRanAway);
                }
                else
                {
                    _dialogueHandler.DisplayBattleInfo("Can't run away");
                    yield return FailEscape();
                }
            }
        }
        yield break;
        IEnumerator FailEscape()
        {
            yield return _dialogueHandler.AwaitAllDialogue();
            _turnBasedCombatHandler.NextTurn();
        }
    }
}