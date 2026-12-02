using System.Collections;
using System;
using System.Collections.Generic;
using UnityEngine;

public class BattleBasedTest : IntegrationTest
{
    private BattleHandler _battleHandler;
    private TurnBasedCombatHandler _turnBasedCombatHandler;
    protected ServiceContainer container;
    private PokemonPartyHandler _pokemonPartyHandler;
    private DialogueHandler _dialogueHandler;
    
    protected TestCompletionCondition testExitCondition;

    protected enum TestCompletionCondition
    {
        EndAfterTurns,EndManually
    };
    protected virtual void DetermineSuccess() { }

    protected void LogSuccess()
    {
        DetermineSuccess();
        if (testExitCondition == TestCompletionCondition.EndAfterTurns)
        {
            EndTest();
        }
    }
    protected virtual void EndTest()
    {
        _battleHandler.EndBattle(BattleEndState.BattleTerminated);
        _turnBasedCombatHandler.OnNewTurn -= DetermineTurnUsage;
        _turnBasedCombatHandler.OnTurnEventsCompleted -= LogSuccess;
    }

    private void CleanUp()
    {
        //Just in-case, some tests end the battle naturally and don't clean this
        _battleHandler.OnBattleEnd -= CleanUp;
        _turnBasedCombatHandler.OnNewTurn -= DetermineTurnUsage;
        _turnBasedCombatHandler.OnTurnEventsCompleted -= LogSuccess;
    }
    protected void EndTest(bool testPassed)
    {
        SetTestStatus(testPassed);
        EndTest();
    }
    protected virtual void DetermineTurnUsage() { }

    protected virtual IEnumerator HandleBattleState()
    {
        _battleHandler = container.Resolve<BattleHandler>();
        _turnBasedCombatHandler = container.Resolve<TurnBasedCombatHandler>();
        _pokemonPartyHandler = container.Resolve<PokemonPartyHandler>();
        _dialogueHandler = container.Resolve<DialogueHandler>();
        var pokemonOperationsHandler = container.Resolve<PokemonOperations>();
        
        var testData = Resources.Load<BattleBasedTestData>(
            DirectoryHandler.GetDirectory(AssetDirectory.Tests) + $"Integration/{testName}/Test Data");
        if (testData is null)
        {
            Debug.LogWarning("Make sure test data is in [test/Integration] folder not just in [Test] folder");
            yield break;
        }
        var testEnemy = Resources.Load<TrainerData>(
            DirectoryHandler.GetDirectory(AssetDirectory.TestAssets) + "Test Enemy");

        testEnemy.trainerName = testData.testEnemyData.trainerDisplayName;
        testEnemy.PokemonParty = testData.testEnemyData.pokemonParty;
        testEnemy.battleType = testData.testEnemyData.battleType;
        

        yield return TestingUtilities.LoadPokemonPartyTestData(testData.pokemonPartyData,_pokemonPartyHandler,pokemonOperationsHandler);
        
        _turnBasedCombatHandler.OnNewTurn += DetermineTurnUsage;
        _turnBasedCombatHandler.OnTurnEventsCompleted += LogSuccess;
        _battleHandler.OnBattleEnd += CleanUp;
        
        yield return _battleHandler.SetBattleTypeAndStart(testEnemy);
        
        yield return _dialogueHandler.AwaitAllDialogue();      
        
        yield return _battleHandler.AwaitBattleCompletion();

        _pokemonPartyHandler.ClearPartyMembers();
        yield return new WaitForSeconds(0.05f);
    }
   
}