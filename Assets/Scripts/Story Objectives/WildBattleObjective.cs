using UnityEngine;
[CreateAssetMenu(fileName = "wild battle obj", menuName = "Objectives/wild battle objective")]
public class WildBattleObjective : StoryObjective
{
    public enum BattleObjectiveOutline
    {
        BeatWildPokemon,CatchWildPokemon
    }
    public BattleObjectiveOutline objectiveOutline;
    public BattleEncounterSource encounterSourceForObjective;
    public bool blockFighting;
    public bool catchExactPokemon;
    public bool forcePokemonToFight;
    public Pokemon pokemonForObjective;
    
    private BattleHandler _battleHandler;
    private EncounterHandler  _encounterHandler;
    private PokemonOperations _pokemonOperationsHandler;
    private WildPokemonAiHandler _wildPokemon;
    
    protected override void OnObjectiveLoaded()
    {
        var dialogueHandler = serviceContainer.Resolve<DialogueHandler>(); 
        _encounterHandler = serviceContainer.Resolve<EncounterHandler>(); 
        _battleHandler = serviceContainer.Resolve<BattleHandler>(); 
        _pokemonOperationsHandler = serviceContainer.Resolve<PokemonOperations>();
        _wildPokemon = serviceContainer.Resolve<WildPokemonAiHandler>();
        
        if(blockFighting)
        {
            _battleHandler.SetBattleOptionPermission(BattleOption.Fight, false);
        }

        if (forcePokemonToFight)
        {
            _battleHandler.OnBattleStarted += ForcePokemonToFight;
        }
        
        if (objectiveOutline == BattleObjectiveOutline.BeatWildPokemon)
        {
            dialogueHandler.DisplayObjectiveText($"Go defeat a {pokemonForObjective.pokemonName}");
            _encounterHandler.OnEncounterTriggered += CheckEncounter;
        }
        else if (objectiveOutline == BattleObjectiveOutline.CatchWildPokemon)
        {
            dialogueHandler.DisplayObjectiveText($"Go catch a {pokemonForObjective.pokemonName}");
            _pokemonOperationsHandler.OnPokeballUsed += CheckIfPokemonCaught;
        }
    }
    private void ForcePokemonToFight()
    {
        _wildPokemon.SetBehavior(BattleAiBehaviorMode.Controlled);
        _wildPokemon.AssignBehaviorAction(_wildPokemon.UseRandomMove);
    }
    private void CheckIfPokemonCaught(Pokemon pokemon,bool isCaught)
    {
        var condition = catchExactPokemon?
            pokemonForObjective.pokemonName == pokemon.pokemonName
            : pokemonForObjective.basePokemonName == pokemon.basePokemonName;
      
        if (!isCaught || !condition)
        {
            return;
        }
        _pokemonOperationsHandler.OnPokeballUsed -= CheckIfPokemonCaught;
        ClearObjective();
    }
    private void CheckEncounter(Pokemon wildPokemon,BattleEncounterSource battleEncounterSource)
    {
        if (pokemonForObjective.pokemonName!=wildPokemon.pokemonName)
        {
            return;
        }
        if (battleEncounterSource == encounterSourceForObjective)
        {
            _battleHandler.OnWildBattleResult += CheckIfWin;
        }
    }

    private void CheckIfWin(bool hasWon)
    {
        if (!hasWon) return;
        if (forcePokemonToFight)
        {
            _battleHandler.OnBattleStarted -= ForcePokemonToFight;
        }
        _encounterHandler.OnEncounterTriggered -= CheckEncounter;
        _battleHandler.OnWildBattleResult -= CheckIfWin;
        ClearObjective();
    }
    protected override void OnObjectiveCleared()
    {
        var overworldStateHandler = serviceContainer.Resolve<OverworldState>(); 
        overworldStateHandler.ClearAndLoadNextObjective();
    }
}
