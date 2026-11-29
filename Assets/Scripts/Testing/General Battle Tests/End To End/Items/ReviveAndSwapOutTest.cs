using System.Collections;
using System.Collections.Generic;

public class ReviveAndSwapOutTest : EndToEndTest, IItemTestable, IBattleTestable
{
    private PokemonPartyHandler _pokemonPartyHandler;
    private BattleHandler _battleHandler;

    private Pokemon _lead;     // p1: alive, faints during the turn
    private Pokemon _benched;  // p3: fainted, revived, must be swapped in
    private Pokemon _partner;
    public override IEnumerator BeginTest(EndToEndTestData testData)
    {
        var battleTestData = (BattleItemUsageEndToEndTestData)testData;

        this.LoadItems(battleTestData.testItems);

        AddTestCaseScenario(() =>
        {
            _lead = _pokemonPartyHandler.Party[0];
            _benched = _pokemonPartyHandler.Party[2];
            _partner = _pokemonPartyHandler.Party[1];
            
            _partner.statusEffect = StatusEffect.Burn;
            _partner.hp = 1;
            _benched.hp = 0;
        });
        AddTestCaseScenario(() =>
        {
            _lead.hp = 1;
        });
        
        AddTestCase("Partner pokemon must faint", () => _partner.hp <= 0);
        
        AddTestCase( new List<TestCaseCondition>
        {
            new ("lead pokemon must faint in the same turn the revive is used",() => _lead.hp <= 0),
            new ("benched pokemon must be revived", () => _benched.hp > 0)
        });

        AddTestCase("revived pokemon must be sent out into the fainted lead's slot (no freeze)",
            () =>
            {
                var slot = _battleHandler.GetParticipant(BattleParticipantKey.Player);
                return slot.isActive
                       && slot.Pokemon != null
                       && slot.Pokemon.pokemonID == _benched.pokemonID
                       && slot.Pokemon.hp > 0;
            });

        this.StartBattle(battleTestData, this);
        yield return null;
    }

    protected override void EndTest()
    {
        this.EndBattle();
    }

    public override void Inject(ServiceContainer container)
    {
        serviceContainer = container;
        testName = "Revive And Swap Out Test";
        _pokemonPartyHandler = container.Resolve<PokemonPartyHandler>();
        _battleHandler = container.Resolve<BattleHandler>();
    }
}
