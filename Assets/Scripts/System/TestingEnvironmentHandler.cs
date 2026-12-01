using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

public enum DevelopmentEnvironment
{
   Testing,Production
}

public class TestingEnvironmentHandler : MonoBehaviour,IInjectable
{ 
   public GameObject testControlsView;
   [SerializeField]private PlayTestHandler playTestHandler;
   public DevelopmentEnvironment environment;
   private Dictionary<int, MessageLog> testingLogs = new();
   private int NextLogID => testingLogs.Count+1;
   private TestingUtilities _testUtils;
   private EndToEndTest currenEndToEndTest;
   
   private DialogueHandler _dialogueHandler;
   private GameLoadingHandler _gameLoadingHandler;
   private InputStateHandler _inputStateHandler;
   private PokemonPartyHandler _pokemonPartyHandler;
   private ServiceContainer _container;
   
   public void Inject(ServiceContainer container)
   {
      _dialogueHandler = container.Resolve<DialogueHandler>();
      _gameLoadingHandler = container.Resolve<GameLoadingHandler>();
      _inputStateHandler = container.Resolve<InputStateHandler>();
      _pokemonPartyHandler = container.Resolve<PokemonPartyHandler>();
      
      _container = container;
      gameObject.SetActive(true);
   }
   public void OnInject()
   {
      
       if (environment == DevelopmentEnvironment.Testing)
       {
           _testUtils = new TestingUtilities();
           //logging
           _dialogueHandler.OnDialogueDisplayed += LogDialogueMessage;
      
           _gameLoadingHandler.playerData = Resources.Load<PlayerData>(DirectoryHandler
               .GetDirectory(AssetDirectory.TestAssets) + "Test Player");
      
           _gameLoadingHandler.StartGame(false);
           StartCoroutine(RunTests());
       }
   }

   public void TerminateBattle()
   {
       _container.Resolve<BattleHandler>().EndBattle(BattleEndState.BattleTerminated);
   }
   public void ValidateEndToEndTestCase()
   {
       if (currenEndToEndTest is null)
       {
           Debug.LogError("Can't use that right now. Only for use during [End-To-End] tests");
           return;
       }
       currenEndToEndTest.ValidateCurrentTestCase(this);
   }
   private void LogDialogueMessage(string newMessage)
   {
      LogMessage(newMessage,TestLogType.Dialogue);
   }
   public void LogMessage(string newMessage,TestLogType type)
   {
      testingLogs.Add(NextLogID,new MessageLog(DateTime.Now,newMessage,type));
   }
   
   private IEnumerator RunTests()
   {
       DirectoryHandler.ClearDirectory(Path.Combine("Assets/Resources", 
           DirectoryHandler.GetDirectory(AssetDirectory.TestLogs)));
       
       //Play Test
       // yield return playTestHandler.BeginTest(_container);
       // yield return new WaitForSeconds(10f);//Allow battle sequence to start
       // yield return _container.Resolve<BattleHandler>().AwaitBattleCompletion();
       // playTestHandler.ClearState();
       
       //End to End Tests
       //yield return HandleEndToEnd();
       
       //Unit Tests
       //yield return HandleUnit();
       
       //Integration Tests
       yield return HandleIntegration();
   }
   private IEnumerator HandleUnit()
   {
       var unitTestHandler = new UnitTestHandler(_container);
       yield return unitTestHandler.RunTests();
       GetLogs("Unit Test Logs.html"); 
       testingLogs.Clear();
       Debug.Log($"UNIT TEST LOGS PRINTED");
       yield return new WaitForSeconds(3f);
       _inputStateHandler.RemoveAllUi();
       yield return new WaitForSeconds(2f);
   }
   private IEnumerator HandleEndToEnd()
   {
       testControlsView.SetActive(true);
       EndToEndTest[] endToEndTests =
       {
           // new RareCandyTest(),
           // new FriendshipBerryTest(),
           // new EvVitaminTest(), 
           // new ModifyPowerpointsTest(),
           // new HmAndTmTest(),
           // new ReviveOverworldTest(),
           // new EtherTest(),
           // new ReviveAndSwapOutTest(),
           // new ReviveBattlePartnerTest(),
           // new PotionTest(),
           // new StatusEffectItemTest(),
           // new BerryItemTest(),
           // new HerbItemTest(),
           // new XItemTest(),
           // new GuardSpecItemTest(),
           // new MoveLockTest(),
           // new ExpGainTest(),
           // new ExpShareTest(),
           // new BonusExpGainTest(),
           // new EvolutionInBattleTest(),
           // new EvolutionStoneTest(),
           // new PokeballTest(),
           // new GiveAndTakeItemTest()
       };
       foreach (var endToEndTest in endToEndTests)
       {
           currenEndToEndTest = endToEndTest;
           
           endToEndTest.Inject(_container);
           yield return new WaitForSeconds(0.5f);
            
           LogMessage($"Running [End-to-End] Test {endToEndTest.testName}",TestLogType.Test);
            
           var testData = Resources.Load<EndToEndTestData>(
               DirectoryHandler.GetDirectory(AssetDirectory.Tests) + $"End To End/{endToEndTest.testName}/Test Data");
           if (testData is null)
           {
               Debug.LogWarning("Make sure test data is in [test/End To End] folder not just in [Test] folder");
               yield break;
           }
           var pokemonOperationsHandler = _container.Resolve<PokemonOperations>();
           yield return TestingUtilities.LoadPokemonPartyTestData(testData.pokemonPartyData,_pokemonPartyHandler,pokemonOperationsHandler);
           _dialogueHandler.EndDialogue();
           
           yield return endToEndTest.BeginTest(testData);
           endToEndTest.testOperationStarted = true;
           //setup initial scenario
           endToEndTest.SetupCurrentScenario();

           yield return new WaitUntil(() => endToEndTest.testCasesCovered);
           yield return endToEndTest.testOperationsComplete;
            
           var testResult = endToEndTest.testStatus == TestStatus.Passed? "passed":"failed";
            
           LogMessage($"[End-to-End] Test {testResult}",endToEndTest.testStatus == TestStatus.Passed
               ? TestLogType.Pass:TestLogType.Error);
            
           if (endToEndTest.testStatus == TestStatus.Failed)
           { 
               Debug.LogWarning($"-------------TEST FAILED---------------");
               break;
           }
           _pokemonPartyHandler.ClearPartyMembers();
           _inputStateHandler.RemoveAllUi();
           yield return new WaitForSeconds(4f);
       }
       GetLogs("End To End Test Logs.html"); 
       testingLogs.Clear();
       Debug.Log($"[End To End] TEST LOGS PRINTED");
       testControlsView.SetActive(false);
       yield return new WaitForSeconds(1f);
   }
   private IEnumerator HandleIntegration()
   { 
       IntegrationTest[] integrationTests = 
       {
            // //Held Items
            //  new ConsumableHeldItemUsageTest(),
            //  new ChoiceBandTest(),
            // //Special Move Logic
            //  new BideTest(),
            //  new HyperBeamTest(),
            //  new MirrorMoveTest(),
            //  new SilverwindBattleEndTest(),
            //  new SilverwindSwapTest(),
            //  new WhirlwindWildBattleTest(),
            //  new WhirlwindTrainerBattleTest(),
            //  new WhirlwindDoubleBattleTest(),
            //  new ThunderTest(),
            //  new Endeavor(),
            //  new RestTest(),
            //  new BellyDrumTest(),
            //  new CovetTest(),
            //  new FalseSwipeTest(),
            //  new FlailTest(),
            //  new FuryCutterTest(),
            //  new TakeDownTest(),
            //  new HazeTest(),
            //  new PursuitTest(),
            //  new PursuitDoubleTargetTest(),
            //  new BrickBreakTest(),
            // //Abilities
            // new HealthBasedDamageBuffTest(),
            //  new StatusEffectDamageBuffTest(),
            //  new ShedSkinTest(),
            //  new StaticTest(),
            //  new ArenaTrapTest(),
            //  new LevitateTest(),
            //  new GutsTest(),
            //  new PickupTest(),
            //  new InnerFocusTest(),
            // // Battle system tests
            // new EnemyPowerpointTest(),
            //  new TrapEffectTest(),
            //  new InfatuationEffectTest(),
            //  new FlinchEffectTest(),
            //  new StruggleTest(),
            //  new StatChangeApplicationTest(),
            // new StatusEffectTest(),
            // new WeatherDamageTest(),
            //  new OnFieldDamageModificationTest(),
            // // Move Based Tests
             //new SpecificMoveDamageTest(),
            // new SemiInvulnerableSingleBattleTest(),
            // new SemiInvulnerableDoubleBattleTest(),
            // new IdentifyTargetMoveTest(),
            // new MultiTargetDamageTest(),
            //  new CreateBarrierMoveTest(),
            //  new HealthDrainTest(),
            //  new HealFromWeatherTest(),
            //  new DamageProtectionMoveTest(),
            //  new ConsecutiveMoveTest()
       };
       foreach(var test in integrationTests)
       {
           test.testingHandler = this;
           test.Inject(_container);
           
           yield return new WaitForSeconds(0.5f);
           
           LogMessage($"<- {test.testName} -> has begun",TestLogType.Test);
           test.onTestResult += GetTestFeedBack;
           yield return new WaitForSeconds(0.01f);
           yield return StartCoroutine(test.BeginTest());
           if (test.testStatus == TestStatus.Failed)
           { 
               Debug.LogWarning($"-------------TEST FAILED---------------");
               break;
           }
           continue;
           void GetTestFeedBack()
           { 
               test.onTestResult -= GetTestFeedBack; 
               LogMessage($"<- {test.testName} -> has {test.testStatus}"
                   ,test.testStatus == TestStatus.Failed?
                       TestLogType.Error:TestLogType.Pass);
           }
       }
       GetLogs("Integration Test Logs.html"); 
       Debug.Log($"Integration TEST LOGS PRINTED");
   }
   private void GetLogs(string logName)
   {
      var baseDir = Path.Combine("Assets/Resources", 
          DirectoryHandler.GetDirectory(AssetDirectory.TestLogs), logName);
      
      StringBuilder rows = new();
      foreach (var log in testingLogs.Values)
      {
         rows.AppendLine($@"
        <tr>
            <td class=""time"">{log.timestamp}</td>
            <td class=""type {log.type.ToString().ToLowerInvariant()}"">{log.type}</td>
            <td>{System.Net.WebUtility.HtmlEncode(log.message)}</td>
        </tr>");
      }
      
      string html =  _testUtils.htmlHeader + rows + _testUtils.htmlFooter;
      File.WriteAllText(baseDir, html);
   }
}

