using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class EnemyPowerpointTest : BattleBasedTest
{
    //Hyper Beam forces a recharge turn after every hit during which the AI is not asked to
    //decide, so one PP gives exactly: T1 = Hyper Beam, T2 = recharge, T3 = first free choice.
    //Starting with 2 PP would push the Water Gun turn out to turn 5.
    private const int HyperBeamStartPp = 1;

    private BattleHandler _battleHandler;
    
    private MoveTestActionSequencer _sequencer;
    private TestCaseHandler _testCaseHandler;
    
    private int _waterGunStartPp;

    //every score calculator the AI has, CheckSwitching is left out on purpose so the
    //enemy can never switch and every decision is a plain move choice
    private static readonly AiFlags[] DecisionFlags =
    {
        AiFlags.CheckBadMove,
        AiFlags.CheckViability,
        AiFlags.CheckStatus,
        AiFlags.CheckSetup,
        AiFlags.CheckPriority
    };

    public override void Inject(ServiceContainer serviceContainer)
    {
        container = serviceContainer;
        _battleHandler = container.Resolve<BattleHandler>();
       
        _sequencer = new MoveTestActionSequencer(container);
        _testCaseHandler = new TestCaseHandler(testingHandler, _sequencer);
        testName = "Enemy Powerpoint Test";

        testExitCondition = TestCompletionCondition.EndManually;
        
        //Turn 1 - Hyper Beam is chosen (score is far above Water Gun) and its PP drops to 0
        _sequencer.AddAction(() =>
        {
            //safety net in case the trainer AI data was not ready during Inject
            TryConfigureEnemyAi();

            PrepareEnemyMoves();

            //player uses false swipe on enemy
            _sequencer.UseMoveOnSpecific(
                0, BattleParticipantKey.Player,
                BattleParticipantKey.Enemy);
        });
        //partner uses false swipe on enemy partner
        _sequencer.AddAction(() =>
        {
            _sequencer.UseMoveOnSpecific(
                0, BattleParticipantKey.PlayerPartner,
                BattleParticipantKey.EnemyPartner);
        });

        //Turn 2 - Hyper Beam recharge turn, the enemy must not choose anything
        _sequencer.AddAction(() =>
        {
            _sequencer.UseMoveOnSpecific(
                0, BattleParticipantKey.Player,
                BattleParticipantKey.Enemy);
        });
        _sequencer.AddAction(() =>
        {
            _sequencer.UseMoveOnSpecific(
                0, BattleParticipantKey.PlayerPartner,
                BattleParticipantKey.EnemyPartner);
        });

        //Turn 3 - Hyper Beam has 0 PP, the AI must fall back to Water Gun instead of stalling
        _sequencer.AddAction(() =>
        {
            _sequencer.UseMoveOnSpecific(
                0, BattleParticipantKey.Player,
                BattleParticipantKey.Enemy);
        });
        _sequencer.AddAction(() =>
        {
            _sequencer.UseMoveOnSpecific(
                0, BattleParticipantKey.PlayerPartner,
                BattleParticipantKey.EnemyPartner);
        });
        
        //Turn 4 - Hyper Beam is still at 0 PP but the enemy now holds a Leppa berry,
        //the AI must treat Hyper Beam as usable again and UseMove must refill it
        _sequencer.AddAction(() =>
        {
            GiveEnemyLeppaBerry();

            _sequencer.UseMoveOnSpecific(
                0, BattleParticipantKey.Player,
                BattleParticipantKey.Enemy);
        });
        _sequencer.AddAction(() =>
        {
            _sequencer.UseMoveOnSpecific(
                0, BattleParticipantKey.PlayerPartner,
                BattleParticipantKey.EnemyPartner);
        });
    }
    private void GiveEnemyLeppaBerry()
    {
        var enemy = _battleHandler.GetParticipant(BattleParticipantKey.Enemy);

        var assetDirectory = DirectoryHandler.GetDirectory(AssetDirectory.Items)
                             + NameDB.GetItem(ItemName.LeppaBerry);
        var berry = InstanceFactory.CreateItem(Resources.Load<Item>(assetDirectory));
        if (berry is null) throw new Exception("Leppa berry asset not found");

        enemy.Pokemon.GiveItem(berry);
    }
    private void TryConfigureEnemyAi()
    {
        var enemyKeys = new[] { BattleParticipantKey.Enemy, BattleParticipantKey.EnemyPartner };
        foreach (var key in enemyKeys)
        {
            var ai = _battleHandler.GetParticipant(key).pokemonTrainerAI;
            if (ai == null || ai.trainerData == null) return;
        }

        foreach (var key in enemyKeys)
        {
            var ai = _battleHandler.GetParticipant(key).pokemonTrainerAI;
            ai.SetBehavior(BattleAiBehaviorMode.Natural);

            var flags = ai.trainerData.trainerAiFlags;
            flags.Clear();
            flags.AddRange(DecisionFlags);
        }
    }
    private Move GetEnemyMove(MoveName moveName)
    {
        var enemy = _battleHandler.GetParticipant(BattleParticipantKey.Enemy);
        return enemy.Pokemon.moveSet
            .First(m => NameDB.ParseMoveName(m.moveName) == moveName);
    }

    private int HyperBeamPp => GetEnemyMove(MoveName.HyperBeam).powerpoints;
    private int WaterGunPp => GetEnemyMove(MoveName.WaterGun).powerpoints;
    
    private void PrepareEnemyMoves()
    {
        var hyperBeam = GetEnemyMove(MoveName.HyperBeam);
        hyperBeam.powerpoints = HyperBeamStartPp;

        //a missed Hyper Beam skips the recharge turn, which would shift
        //every later turn, so force it to land.
        hyperBeam.isSureHit = true;

        _waterGunStartPp = WaterGunPp;
    }
    
    public override IEnumerator BeginTest()
    {
        //PP is deducted when the turn is saved (BattleHandler.UseMove), so the PP values
        //tell us exactly which move the AI chose, whether or not it hit
//Turn 1
        _testCaseHandler.AddTestCase(new List<TestCaseCondition>
        {
            new("Hyper Beam was chosen (PP deducted down to 0)",
                () => HyperBeamPp == HyperBeamStartPp - 1),
            new("Water Gun was not chosen while Hyper Beam still had PP",
                () => WaterGunPp == _waterGunStartPp)
        });

//Turn 2
        _testCaseHandler.AddTestCase(new List<TestCaseCondition>
        {
            new("Enemy recharged, Hyper Beam was not used again",
                () => HyperBeamPp == 0),
            new("Enemy recharged, Water Gun was not chosen on the recharge turn",
                () => WaterGunPp == _waterGunStartPp)
        });

//Turn 3
        _testCaseHandler.AddTestCase(new List<TestCaseCondition>
        {
            new("Water Gun was chosen after Hyper Beam reached 0 PP",
                () => WaterGunPp == _waterGunStartPp - 1),
            new("Hyper Beam was not used at 0 PP",
                () => HyperBeamPp == 0)
        });
        
//Turn 4
        _testCaseHandler.AddTestCase(new List<TestCaseCondition>
        {
            new("Leppa berry let the enemy use Hyper Beam at 0 PP (10 restored, 1 spent)",
                () => HyperBeamPp == 9),
            new("Leppa berry was consumed",
                () =>
                {
                    var pokemon = _battleHandler.GetParticipant(BattleParticipantKey.Enemy).Pokemon;
                    //the item may already be removed, or still be present with quantity 0
                    return !pokemon.hasItem || pokemon.heldItem.quantity <= 0;
                }),
            new("Water Gun was not chosen while Leppa made Hyper Beam usable",
                () => WaterGunPp == _waterGunStartPp - 1)
        });
        
        //for testing purposes, disable the switch style
        _battleHandler.SetBattleStyle((int)BattleHandler.BattlesStyle.Set);

        yield return HandleBattleState();
        onTestResult.Invoke();
    }

    protected override void DetermineSuccess()
    {
        var caseExists = _testCaseHandler.CheckForCurrentTestCase(CheckTestEnd, TestCaseFailed);
        if (!caseExists)
        {
            CheckTestEnd();
        }
        return;

        void CheckTestEnd()
        {
            if (_sequencer.SequenceComplete())
            {
                _battleHandler.SetBattleStyle((int)BattleHandler.BattlesStyle.Switch);
                EndTest(true);
            }
        }
        void TestCaseFailed()
        {
            Debug.Log($"[EnemyPowerpointTest] Hyper Beam PP: {HyperBeamPp} " +
                      $"| Water Gun PP: {WaterGunPp} (started at {_waterGunStartPp})");
            
            _battleHandler.SetBattleStyle((int)BattleHandler.BattlesStyle.Switch);
            EndTest(false);
        }
    }

    protected override void DetermineTurnUsage()
    {
        var currentParticipant = _battleHandler.GetCurrentParticipant();
        if (currentParticipant.participantKey is BattleParticipantKey.Enemy or BattleParticipantKey.EnemyPartner)
        {
            return;
        }
        _sequencer.CallNextAction();
    }
}