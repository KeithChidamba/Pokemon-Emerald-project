using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;
using UnityEngine;

public enum DamageCalculationModifier
{
    Barrier,Ability,FieldModifiers,SemiInvulnerable,StatusEffect
}
public enum StatChangeModifier
{
    Ability,HeldItem,StatusEffect
}
public class MoveSequenceHandler:MonoBehaviour,IInjectable
{
    private readonly float[] _statLevels = {0.25f,0.29f,0.33f,0.4f,0.5f,0.67f,1f,1.5f,2f,2.5f,3f,3.5f,4f};
    private readonly float[] _accuracyAndEvasionLevels = {0.33f,0.375f,0.43f,0.5f,0.6f,0.75f,1f,1.33f,1.67f,2f,2.33f,2.67f,3f};
    private readonly float[] _critLevels = {6.25f,12.5f,25f,50f};
    
    [SerializeField]private List<OnFieldDamageModifier> _onFieldDamageModifiers = new();
    [SerializeField]private List<DamageDisplayData> _damageDisplayQueue = new();
    [SerializeField]private List<HealthGainData> _healhGainQueue = new();
    
    [SerializeField]private bool doingMove;
    [SerializeField]private bool repeatingMoveCycle;
    private bool _cancelMove;
    private bool _processingOrder;
    [SerializeField]private bool displayingDamage;
    [SerializeField]private bool displayingHealthGain;

    /// <summary>
    /// [For Testing] signature(Modifier source -> initial damage -> final damage).
    /// Users of this specific event (Tests) will check if the damage changed themselves
    /// </summary>
    public event Action<DamageCalculationModifier,float, float> OnDamageModified;
    /// <summary>
    /// [For Testing] signature(Modifier source -> Stat -> initial stat value -> final stat value)
    /// </summary>
    public event Action<BattleParticipant,StatChangeModifier,Stat,float,float> OnStatModified;
    /// <summary>
    /// End of damage calculation -> signature(attacker,victim,move,final move damage).
    /// This event also represents a reliable way to know a move has hit
    /// </summary>
    public event Action<BattleParticipant,BattleParticipant,Move,float> OnMoveHit;

    public event Action OnMoveComplete;
    
    private DialogueHandler _dialogueHandler;
    private BattleVisuals _battleVisualsHandler;
    private BattleHandler _battleHandler;
    private MoveLogicHandler _moveLogicHandler;
    private BattleOperations _battleOperations;
    
    public void Inject(ServiceContainer container)
    {
        _battleOperations = container.Resolve<BattleOperations>();
        _dialogueHandler = container.Resolve<DialogueHandler>();
        _battleVisualsHandler = container.Resolve<BattleVisuals>();
        _battleHandler = container.Resolve<BattleHandler>();
        _moveLogicHandler = container.Resolve<MoveLogicHandler>();
        gameObject.SetActive(true);
    }

    public void OnInject()
    {
        OnMoveHit = null;
        _battleHandler.OnBattleEnd += ClearState;
    }

    private void ClearState()
    {
        _onFieldDamageModifiers.Clear();
    }

    public void BeginMoveExecution(Turn turn)
    {
        doingMove = true;
        OnMoveComplete = null;
        var attacker = _battleHandler.GetParticipant(turn.attackerKey);
        var victim = _battleHandler.GetParticipant(turn.victimKey);
        StartCoroutine(MoveSequence(turn,attacker,victim));
    }
    private IEnumerator MoveSequence(Turn currentTurn,BattleParticipant attacker,BattleParticipant victim)
    {
        var move = currentTurn.move;
        var moveEffectiveness = _battleOperations.CheckTypeEffectiveness(victim, move.type);
        if (moveEffectiveness == 0 && !move.isMultiTarget
                                   && !move.hasTypelessEffect 
                                   && !move.isSelfTargeted)
        {
            _dialogueHandler.DisplayBattleInfo("It doesn't affect " + victim.Pokemon.pokemonDisplayName);
        }
        else
        {
            if (move.effectType != EffectType.PipeLine)
            {
                yield return _moveLogicHandler.DetermineMoveLogic(attacker,victim,currentTurn);
            }
            else
            {
                var battleSequenceEvents = new List<BattleSequenceEvent>
                {
                    new (DealDamage, move.moveDamage > 0),
                    new (CheckVictimVulnerabilityToStatus, move.hasStatus),
                    new (CheckStatChangeApplicability, move.canChangeStats),
                    new (FlinchEnemy, move.canCauseFlinch),
                    new (ConfuseEnemy, move.canCauseConfusion),
                    new (TrapEnemy, move.canTrap),
                    new (InfatuateEnemy, move.canInfatuate)
                };
                _battleHandler.OnFaintSequenceComplete += CancelMoveSequence;
                foreach (var battleEvent in battleSequenceEvents)
                {
                    if (_cancelMove)
                        break;
                    yield return _dialogueHandler.AwaitAllDialogue();
                    
                    if (!battleEvent.Condition) continue;
                    _processingOrder = true;
                    battleEvent.Execute(move,attacker,victim);
                    yield return new WaitUntil(() => !_processingOrder);
                    yield return AwaitDamageDisplay();
                    yield return _dialogueHandler.AwaitAllDialogue();
                } 
                _battleHandler.OnFaintSequenceComplete -= CancelMoveSequence;
            }
        }
        
        yield return _dialogueHandler.AwaitAllDialogue();
        yield return AwaitDamageDisplay();
        yield return AwaitHealthGainDisplay();
        ResetMoveUsage();
        yield break;
        void CancelMoveSequence(BattleParticipant participant)
        {
            //victim faints after damage, so the rest of move effect is ignored
            if(participant.participantKey == victim.participantKey)
            {
                _cancelMove = true;
            }
        }
    }
    private void ResetMoveUsage()
    {
        OnMoveComplete?.Invoke();
        if (repeatingMoveCycle)
        {
            repeatingMoveCycle = false;
            return;
        }
        doingMove = false;
        _cancelMove = false;
    }

    public void AllowMoveRepeat()
    {
        repeatingMoveCycle = true;
    }
    public void ResetAfterBattleTermination()
    {
        doingMove = false;
    }
    public IEnumerator AwaitMoveCompletion()
    {
        yield return new WaitUntil(() => !doingMove);
    }
    public IEnumerator AwaitDamageDisplay()
    {
        yield return new WaitUntil(()=> !displayingDamage);
    }
    public IEnumerator AwaitHealthGainDisplay()
    {
        yield return new WaitUntil(()=> !displayingHealthGain);
    }
    public IEnumerator DealConfusionDamage(BattleParticipant confusionVictim)
    {
        var confusionDamage = CalculateConfusionDamage(confusionVictim);
        
        DisplaySpecialDamage(confusionVictim,predefinedDamage:confusionDamage);
        
        yield return AwaitDamageDisplay();
    }
    
    private float CalculateConfusionDamage(BattleParticipant confusionVictim)
    {
        int level = confusionVictim.Pokemon.currentLevel;
        float levelFactor = ((level * 2f) / 5f) + 2f;
        int power = 40;
        float attackDefenseRatio = confusionVictim.Pokemon.attack 
                                   / Mathf.Max(1, confusionVictim.Pokemon.defense);

        float randomFactor = Utility.RandomRange(217, 256) / 255f;
        
        float baseDamage = ((levelFactor * power * attackDefenseRatio) / 50f) + 2f;

        int damage = Mathf.FloorToInt(baseDamage * randomFactor);

        return damage;
    }
    public IEnumerator DealStruggleDamage(BattleParticipant struggleVictim,BattleParticipant struggleUser,Move struggleMove)
    {
        var struggleDamage = CalculateStruggleDamage(struggleVictim,struggleUser,struggleMove);
        
        DisplaySpecialDamage(struggleVictim, predefinedDamage:struggleDamage);
        
        yield return AwaitDamageDisplay();
        
        float recoil = Mathf.Floor(struggleUser.Pokemon.maxHp * 0.25f);
        
        DisplaySpecialDamage(struggleUser,predefinedDamage:recoil);
        
        yield return AwaitDamageDisplay();
    }
    private float CalculateStruggleDamage(BattleParticipant victim,BattleParticipant struggleUser,Move struggle)
    {
        var critValue = GetCritValue(struggleUser.Pokemon);
        if (critValue > 1)
        {
            _dialogueHandler.DisplayBattleInfo("Critical Hit!");
        }
        
        float levelFactor = ((struggleUser.Pokemon.currentLevel * 2f) / 5f) + 2f;
        
        float attackDefenseRatio = SetAtkDefRatio(critValue, false, struggleUser, victim);
        
        float power = 50f;
        
        float randomFactor = Utility.RandomRange(217, 256) / 255f;
        
        float baseDamage = ((levelFactor * power * attackDefenseRatio) / 50f) + 2f;
        
        float damageModifier = critValue * randomFactor;

        int damageDealt = Mathf.FloorToInt(baseDamage * damageModifier);
        
        var damageAfterAbilityBuff = Mathf.FloorToInt(struggleUser.abilityHandler.AccountForAbilityModifiers(victim, struggle, damageDealt));
        OnDamageModified?.Invoke(DamageCalculationModifier.Ability,damageDealt,damageAfterAbilityBuff);

        float damageAfterStatusEffect = Mathf.FloorToInt(struggleUser.statusHandler.AccountForStatusInDamage(struggle,damageAfterAbilityBuff));
        if (damageAfterStatusEffect > damageAfterAbilityBuff || damageAfterStatusEffect < damageAfterAbilityBuff)
        {
            OnDamageModified?.Invoke(DamageCalculationModifier.StatusEffect,damageAfterAbilityBuff,damageAfterStatusEffect);
        }
        
        int finalDamage = Mathf.FloorToInt(AccountForVictimsBarriers(struggle, victim, damageAfterStatusEffect));
        if(finalDamage > damageAfterStatusEffect || finalDamage < damageAfterStatusEffect)
        {
            OnDamageModified?.Invoke(DamageCalculationModifier.Barrier, damageAfterStatusEffect, finalDamage);
        }

        OnMoveHit?.Invoke(struggleUser,victim,struggle,finalDamage);
        return finalDamage;
    }

    private int GetCritValue(Pokemon pokemon)
    {
        if (!_critLevels.Contains(pokemon.critChance))
        {
            return 1;
        }
        if (Utility.RandomRange100() < pokemon.critChance)
        {
            return 2;
        }
        return 1;
    }
    private bool IsInvincible(Move move,BattleParticipant victim)
    {
         if (victim.canBeDamaged) return false;
         
         _dialogueHandler.DisplayBattleInfo(victim.Pokemon.pokemonDisplayName+" protected itself");
         
         if (!move.isMultiTarget)
         {
             //cancel early because victim is protected
             _cancelMove = true;
         }
         return true;
    }
    public float CalculateMoveDamage(Move move,BattleParticipant attacker,BattleParticipant victim,bool isTypeless=false)
    {
        if (move.moveDamage == 0) return 0;
        
        if (IsInvincible(move, victim)) return 0;
        
        //calc crit
        var critValue = GetCritValue(attacker.Pokemon);
        
        if (critValue > 1f) _dialogueHandler.DisplayBattleInfo("Critical Hit!");
        
        float levelFactor = ((attacker.Pokemon.currentLevel * 2f) / 5f) + 2f;
        
        float attackDefenseRatio = SetAtkDefRatio(critValue, move.isSpecial, attacker, victim);

        float stab = _battleOperations.IsStab(attacker.Pokemon, move.type) ? 1.5f : 1f;
        
        float typeEffectiveness = isTypeless? 1f 
            :_battleOperations.CheckTypeEffectiveness(victim, move.type);
        
        float randomFactor = Utility.RandomRange(217, 256) / 255f;

        float baseDamage = ((levelFactor * move.moveDamage * attackDefenseRatio) / 50f) + 2f;
        
        var semiInvulnerableMod = GetSemiInvulnerableModifiers(victim, move.moveName);
        if (semiInvulnerableMod == 0)
        {
            Debug.LogError($"Semi invulnerable data has an invalid damage multiplier of 0 move name: {move.moveName}");
        }
        
        var damageAfterSemiBuff = baseDamage * semiInvulnerableMod;
        if (semiInvulnerableMod > 1f || semiInvulnerableMod < 1f)
        {
            OnDamageModified?.Invoke(DamageCalculationModifier.SemiInvulnerable,baseDamage,damageAfterSemiBuff);
        }
        baseDamage = damageAfterSemiBuff;
        
        float damageModifier = critValue * stab * typeEffectiveness * randomFactor;
        
        int damageDealt = Mathf.FloorToInt(baseDamage * damageModifier);
        
        var damageAfterAbilityBuff = Mathf.FloorToInt(attacker.abilityHandler.AccountForAbilityModifiers(victim,move,damageDealt));
        OnDamageModified?.Invoke(DamageCalculationModifier.Ability,damageDealt,damageAfterAbilityBuff);
        
        float damageAfterStatusEffect = Mathf.FloorToInt(attacker.statusHandler.AccountForStatusInDamage(move,damageAfterAbilityBuff));
        if (damageAfterStatusEffect > damageAfterAbilityBuff || damageAfterStatusEffect < damageAfterAbilityBuff)
        {
            OnDamageModified?.Invoke(DamageCalculationModifier.StatusEffect,damageAfterAbilityBuff,damageAfterStatusEffect);
        }
        
        int damageAfterFieldModifiers = Mathf.FloorToInt(ApplyFieldDamageModifiers(damageAfterStatusEffect,move.type.typeEnum));
        
        OnDamageModified?.Invoke(DamageCalculationModifier.FieldModifiers,damageAfterStatusEffect,damageAfterFieldModifiers);
        
        int finalDamage = Mathf.FloorToInt(AccountForVictimsBarriers(move,victim,damageAfterFieldModifiers));
        if(finalDamage > damageAfterFieldModifiers || finalDamage < damageAfterFieldModifiers)
        {
            OnDamageModified?.Invoke(DamageCalculationModifier.Barrier, damageAfterFieldModifiers, finalDamage);
        }
        
        OnMoveHit?.Invoke(attacker,victim,move,finalDamage);
        return finalDamage;
    }

    private float GetSemiInvulnerableModifiers(BattleParticipant victim,string moveName)
    {
        if(victim.isSemiInvulnerable)
        { 
            var semiInvulnerability = victim.semiInvulnerabilityData
                .semiInvulnerabilities.FirstOrDefault(s => s.GetName() == moveName);
            if (semiInvulnerability is not null)
            {
                return semiInvulnerability.damageMultiplier;
            }
        }
        return 1f;
    }
    private float ApplyFieldDamageModifiers(float currentDamage, PokemonType moveType)
    {
        float modifier = 1f;

        foreach (var fieldEffect in _onFieldDamageModifiers)
        {
            foreach (var damageModifier in fieldEffect.modifierInfo.damageModifiers)
            {
                if (damageModifier.typeAffected == moveType)
                {
                    modifier *= damageModifier.damageFactor;
                }
            }
        }
        return currentDamage * modifier;
    }
    
    private float AccountForVictimsBarriers(Move move,BattleParticipant victim,float damage)
    {
        var victimTeam = _battleHandler.GetTeam(victim.participantKey);
        foreach (var barrier in victimTeam.barriers)
        {
            if ((move.isSpecial && barrier.barrierName == NameDB.GetMoveName(MoveName.LightScreen))
                || (!move.isSpecial && barrier.barrierName == NameDB.GetMoveName(MoveName.Reflect)))
                return  damage-(damage*barrier.barrierEffect);
        }
        return damage;
    }
    private float SetAtkDefRatio(int crit, bool isSpecial, BattleParticipant currentAttacker, BattleParticipant victim)
    {
        float atk, def;
        bool canIgnoreStages = currentAttacker.Pokemon.currentLevel >= victim.Pokemon.currentLevel  && crit == 2;
        if (!isSpecial)
        {
            atk = canIgnoreStages && currentAttacker.statData.attack < currentAttacker.Pokemon.attack
                ? currentAttacker.Pokemon.attack  // Ignore stat change
                : currentAttacker.statData.attack;
            
            def = canIgnoreStages && victim.statData.defense > victim.Pokemon.defense
                ? victim.Pokemon.defense  // Ignore stat change
                : victim.statData.defense;
        }
        else
        {
            atk = canIgnoreStages && currentAttacker.statData.spAtk < currentAttacker.Pokemon.specialAttack
                ? currentAttacker.Pokemon.specialAttack
                : currentAttacker.statData.spAtk;
            
            def = canIgnoreStages && victim.statData.spDef > victim.Pokemon.specialDefense
                ? victim.Pokemon.specialDefense
                : victim.statData.spDef;
        }
        return atk / def;
    }
    public void HealthGainDisplay(float healthGained,PokemonStateHandler pokemonState)
    {
        var data = new HealthGainData(healthChange:healthGained, pokemonState:pokemonState);
        _healhGainQueue.Add(data);
        if (!displayingHealthGain) StartCoroutine(ProcessHealthGainDisplay());
    }
    
    public void DisplaySpecialDamage(BattleParticipant victim, 
        float predefinedDamage
        ,DamageSource damageSource=DamageSource.Normal) 
    {
        var data = new DamageDisplayData(damageSource,affectedParticipant:victim,
            displayEffectiveness:false
            , healthChange:predefinedDamage);
        
        _damageDisplayQueue.Add(data);
        if (!displayingDamage) StartCoroutine(ProcessDamageDisplay());
    }
    
    public void DisplayMoveDamage(Move move,BattleParticipant attacker, BattleParticipant victim
        , bool displayEffectiveness = true)
    {
        var damage = CalculateMoveDamage(move,attacker, victim);
        DisplaySpecificMoveDamage(move,victim,damage,displayEffectiveness);
    }
    
    public void DisplaySpecificMoveDamage(Move move,BattleParticipant victim,
        float specificDamage,bool displayEffectiveness = true) 
    {
        var typeEffectiveness = _battleOperations.CheckTypeEffectiveness(victim, move.type);
        var data = new DamageDisplayData(DamageSource.Normal,
            affectedParticipant:victim
            ,displayEffectiveness:displayEffectiveness,healthChange:specificDamage
            ,effectivenessScore:typeEffectiveness);
        
        _damageDisplayQueue.Add(data);
        
        if (!displayingDamage) StartCoroutine(ProcessDamageDisplay());
    }
    IEnumerator ProcessHealthGainDisplay()
    {
        displayingHealthGain = true; 
        while (_healhGainQueue.Count > 0)
        {
            var data = _healhGainQueue[0];
            var affectedPokemon = data.pokemonState.pokemon;
           
            var healthAfterChange = Mathf.Clamp(
                affectedPokemon.hp + data.healthChange
                ,0,affectedPokemon.maxHp);
            
            float displayHp = affectedPokemon.hp;
            
            //visual speed of hp bar[values are based on visual feel]
            float healthDifference = healthAfterChange - displayHp;
            float t = Mathf.InverseLerp(1f, 300f, healthDifference);
            t = Mathf.Sqrt(t);
            float healthGainSpeed = Mathf.Lerp(5f, 75f, t);
            
            while (displayHp < healthAfterChange)
            {
                float newHp = Mathf.MoveTowards(displayHp, healthAfterChange
                    ,data.pokemonState.healthPhase  * healthGainSpeed * Time.unscaledDeltaTime);
                displayHp = newHp;
                affectedPokemon.hp =  Mathf.Floor(displayHp);
                data.pokemonState.NotifyHealthChange();
                yield return null;
            }
            yield return new WaitUntil(() => affectedPokemon.hp >= Mathf.Floor(healthAfterChange));
            _healhGainQueue.RemoveAt(0);
        }
        displayingHealthGain = false;
    }
    private IEnumerator ProcessDamageDisplay()
    {
        displayingDamage = true; 
        while (_damageDisplayQueue.Count > 0)
        {
            var data = _damageDisplayQueue[0];
            var damage = data.healthChange;
            
            if (damage == 0)
            {//protected enemy
                {
                    _damageDisplayQueue.RemoveAt(0);
                    continue;
                }
            }

            StartCoroutine(_battleVisualsHandler.DisplayDamageTakenVisual(data));
            
            yield return new WaitForSecondsRealtime(0.5f);
            var affectedPokemon = data.affectedParticipant.Pokemon;
            var state = data.affectedParticipant.pokemonState;
            
            var healthAfterChange = Mathf
                .Clamp(affectedPokemon.hp - damage,0,affectedPokemon.maxHp);
            float displayHp = affectedPokemon.hp;
            while (displayHp > healthAfterChange)
            {
                float newHp = Mathf.MoveTowards(displayHp, healthAfterChange,
                    (53f/state.healthPhase) * Time.unscaledDeltaTime);
                displayHp = newHp;
                affectedPokemon.hp =  Mathf.Floor(displayHp);
                yield return null;
            }
            yield return new WaitUntil(() => affectedPokemon.hp <= healthAfterChange);
            affectedPokemon.hp =  Mathf.Floor(healthAfterChange);
            
            if (data.displayEffectiveness)
            {
                DisplayEffectiveness(data.effectivenessScore,data.affectedParticipant);
            }
            data.affectedParticipant.pokemonState.NotifyHealthChange();  
            _damageDisplayQueue.RemoveAt(0);
            yield return _dialogueHandler.AwaitAllDialogue();
            yield return null;
        }
        displayingDamage = false;
    }
    public void DisplayEffectiveness(float typeEffectiveness,BattleParticipant victim)
    {
        if (Mathf.FloorToInt(typeEffectiveness) == 1) return;
        string message;
        if (typeEffectiveness == 0)
        {
            message = "It doesn't affect " + victim.Pokemon.pokemonDisplayName + "!";
        }
        else
        {
            message = typeEffectiveness > 1? "It's Super effective!"
                :"It's not very effective!";
        }
        _dialogueHandler.DisplayBattleInfo(message);
    }
    
    private void DealDamage(Move move,BattleParticipant attacker, BattleParticipant victim)
    {
        if (move.isMultiTarget)
        {
            StartCoroutine(AwaitMultiTargetDamage());
        }
        else if (move.dealSpecificDamage)
        {
            var specificDamage = move.GetDynamicModule<EffectValueInfo>().effectValue;
            DisplaySpecificMoveDamage(move,victim,specificDamage:specificDamage);
            _processingOrder = false;
        }
        else
        {
            DisplayMoveDamage(move,attacker,victim);
            _processingOrder = false;
        }
        return;
        IEnumerator AwaitMultiTargetDamage()
        {
            yield return _moveLogicHandler.HandleMultiTargetDamage(move, attacker);
            _processingOrder = false;
        }
    } 
    
    private List<BattleParticipant> GetReachableMultiTargets(Move move, BattleParticipant attacker)
    {
        var reachable = new List<BattleParticipant>();
        foreach (var enemy in attacker.currentEnemies.ToList())
        {
            if (!enemy.isActive || enemy.Pokemon is not { hp: > 0 }) continue;

            if (enemy.IsReachableBy(move, out _))
            {
                reachable.Add(enemy);
            }
            else
            {
                _dialogueHandler.DisplayBattleInfo(enemy.Pokemon.pokemonDisplayName +
                                                   enemy.semiInvulnerabilityData.displayMessage);
            }
        }
        return reachable;
    }
    private void CheckVictimVulnerabilityToStatus(Move move, BattleParticipant attacker, BattleParticipant victim)
    {
        if (move.isMultiTarget && !move.isSelfTargeted)
        {
            var targets = GetReachableMultiTargets(move, attacker);

            if (Utility.RandomRange100() <= move.statusChance)
            {
                foreach (var enemy in targets)
                {
                    if (enemy.Pokemon.statusEffect != StatusEffect.None)
                    {
                        if (move.moveDamage == 0)
                        {
                            var rejection = move.statusEffect == enemy.Pokemon.statusEffect
                                ? $"{enemy.Pokemon.pokemonDisplayName} already has a {enemy.Pokemon.statusEffect} effect!"
                                : "but it failed!";
                            _dialogueHandler.DisplayBattleInfo(rejection);
                        }
                        continue;
                    }

                    if (!enemy.canBeDamaged)
                    {
                        _dialogueHandler.DisplayBattleInfo(enemy.Pokemon.pokemonDisplayName + " protected itself");
                        continue;
                    }

                    HandleStatusApplication(enemy, move, true);
                }
            }
            _processingOrder = false;
            return;
        }

        //---- single-target path, unchanged ----
        if (victim.Pokemon.statusEffect != StatusEffect.None)
        {
            if (move.moveDamage == 0)
            {
                //only display message for status-condition-only moves
                var statusRejectionMessage = move.statusEffect == victim.Pokemon.statusEffect ?
                    $"{victim.Pokemon.pokemonDisplayName} already has a {victim.Pokemon.statusEffect} effect!"
                    : "but it failed!";
                _dialogueHandler.DisplayBattleInfo(statusRejectionMessage);
            }
            _processingOrder = false;
            return;
        }

        if (victim.Pokemon.hp <= 0)
        {
            _processingOrder = false;
            return;
        }

        if (!victim.canBeDamaged)
        {
            _dialogueHandler.DisplayBattleInfo(victim.Pokemon.pokemonDisplayName + " protected itself");
            _processingOrder = false;
            return;
        }
        if (Utility.RandomRange100() <= move.statusChance)
        {
            HandleStatusApplication(victim, move, true);
        }
        _processingOrder = false;
    }
    
    private bool CheckInvalidStatusEffect(StatusEffect status,PokemonType typeName,Move move)
    {
        List<(StatusEffect status, PokemonType type)> invalidCombinations = new()
        {
            new(StatusEffect.Poison, PokemonType.Poison),
            new(StatusEffect.BadlyPoison, PokemonType.Poison),
            new(StatusEffect.Burn, PokemonType.Fire),
            new(StatusEffect.Paralysis, PokemonType.Electric),
            new(StatusEffect.Freeze, PokemonType.Ice)
        };
        
        foreach(var invalidCombo in invalidCombinations)
        {
            if (typeName == invalidCombo.type && status == invalidCombo.status)
            {
                if (move.moveDamage == 0) 
                {//if its only a status causing move
                    _dialogueHandler.DisplayBattleInfo("It failed");
                }
                return true;
            }
        }
        return false;
    }
    public void HandleStatusApplication(BattleParticipant victim,Move move, bool displayMessage)
    {
        if (victim.Pokemon.hp == 0) return;
        foreach (var type in victim.Pokemon.types)
        {
            if (CheckInvalidStatusEffect(move.statusEffect, type.typeEnum, move))
            {
                return;
            }
        }
        if (displayMessage)
        {
            _dialogueHandler.DisplayBattleInfo($"{victim.Pokemon.pokemonDisplayName} {GetStatusMessage(move.statusEffect)}");
        }
        ApplyStatusToVictim(victim,move.statusEffect);
    }
    private static string GetStatusMessage(StatusEffect status)
    {
         var displayMessage = status switch
            {
                StatusEffect.Paralysis=>"was paralyzed",
                StatusEffect.Burn=>"was burned",
                StatusEffect.BadlyPoison=>"was badly poisoned",
                StatusEffect.Poison=>"was poisoned",
                StatusEffect.Sleep=>"fell fast asleep",
                StatusEffect.Freeze=>"was frozen",
                _=>""
            };
        return displayMessage;
    }
    public void ApplyStatusToVictim(BattleParticipant participant,StatusEffect status, int numTurns=0)
    {
        var numTurnsOfStatus = 0;
        if (numTurns != 0)
        {
            participant.statusHandler.GetStatusEffect(status,numTurns);
        }
        else
        {
            if(status==StatusEffect.Sleep)
            {
                numTurnsOfStatus = Utility.GetRandomChance(CommonRandom.Rnd5);
            }
        }
        participant.statusHandler.GetStatusEffect(status,numTurnsOfStatus);
    }

    private void TrapEnemy(Move move,BattleParticipant attacker, BattleParticipant victim)
    {
        var trapData = move.GetDynamicModule<TrapDataInfo>();

        if (trapData.trapType == TrapDataInfo.TrapType.RandomDurationFromMove)
        {
            trapData.SetRandomDuration();
        }
        
        _battleHandler.OnSwitchOut += RemoveOnSwitchOrFaint;
        victim.statusHandler.SetupTrapDuration(trapData);
        _processingOrder = false;
        return;
        void RemoveOnSwitchOrFaint(BattleParticipant switcher)
        {
            if (switcher.participantKey == attacker.participantKey)
            {
                _battleHandler.OnSwitchOut -= RemoveOnSwitchOrFaint;
                victim.statusHandler.RemoveTrap(trapData.trapType);
            }
        }
    }
    
    /// <summary>
    /// For use in general trapping logic, outside move sequence.
    /// Does not have dedicated trap messages.
    /// </summary>
    public void ApplyTrap(BattleParticipant victim,TrapDataInfo.TrapType type, int numTurns=0)
    {
        var trapData = new TrapDataInfo { trapType = type ,trapDuration = numTurns};
        victim.statusHandler.SetupTrapDuration(trapData,false);
    }
    private void ConfuseEnemy(Move move,BattleParticipant attacker, BattleParticipant victim)
    {
        if (victim.isConfused)
        {
            _processingOrder = false;
            return;
        }
        if (move.isSelfTargeted)
            ApplyConfusion(attacker,move);
        else
        {
            if (victim.canBeDamaged)
                ApplyConfusion(victim,move);
            else
                _dialogueHandler.DisplayBattleInfo(victim.Pokemon.pokemonDisplayName + " protected itself");
        }
        _processingOrder = false;
    }

    private void ApplyConfusion(BattleParticipant victimOfConfusion,Move move)
    {
        if (Utility.RandomRange100() <= move.statusChance)
        {
            var randomNumTurns = Utility.GetRandomChance(CommonRandom.Rnd5);
            _dialogueHandler.DisplayBattleInfo(victimOfConfusion.Pokemon.pokemonDisplayName
                                                        + " was confused");
            victimOfConfusion.statusHandler.GetConfusion(randomNumTurns);
        }
    }
    private void FlinchEnemy(Move move,BattleParticipant attacker, BattleParticipant victim)
    {
        if (!victim.canBeDamaged || !victim.canBeFlinched)
        {
            _processingOrder = false;
            return;
        }
        if (Utility.RandomRange100() <= move.statusChance)
        {
            victim.canAttack = false;
            victim.isFlinched = true;
        }
        _processingOrder = false;
    }

    private void InfatuateEnemy(Move move,BattleParticipant attacker, BattleParticipant victim)
    {
        if (victim.isInfatuated)
        {
            _dialogueHandler.DisplayBattleInfo(victim.Pokemon.pokemonDisplayName+" is already in love!");
            _processingOrder = false;
            return;
        }
        if (!victim.canBeDamaged || !victim.canBeInfatuated)
        {
            _processingOrder = false;
            return;
        }
        if (victim.Pokemon.gender == Gender.None 
            || attacker.Pokemon.gender == Gender.None
            || attacker.Pokemon.gender == victim.Pokemon.gender)
        {
            _dialogueHandler.DisplayBattleInfo("but it failed!");
            _processingOrder = false;
            return;
        }

        _battleHandler.OnSwitchOut += RemoveOnSwitchOrFaint;
        victim.isInfatuated = true;
        _processingOrder = false;
        return;
        void RemoveOnSwitchOrFaint(BattleParticipant switcher)
        {
            if (switcher.participantKey == attacker.participantKey)
            {
                _battleHandler.OnSwitchOut -= RemoveOnSwitchOrFaint;
                victim.isInfatuated = false;
            }
        }
    }


    void CheckStatChangeApplicability(Move move,BattleParticipant attacker, BattleParticipant victim)
    {
        if (Utility.RandomRange100() <= move.buffOrDebuffChance)
        {
            StartCoroutine(HandleStatChangeApplication(move, attacker, victim));
        }
        else
        {
            _processingOrder = false; 
        }
    }
    private IEnumerator HandleStatChangeApplication(Move move, BattleParticipant attacker, BattleParticipant victim)
    {
        List<BattleParticipant> multiTargets = null;
        if (!move.isSelfTargeted && move.isMultiTarget)
        {
            multiTargets = GetReachableMultiTargets(move, attacker);
            yield return _dialogueHandler.AwaitAllDialogue();
        }

        foreach (var buffData in move.buffOrDebuffData)
        {
            if (move.isSelfTargeted)
            {
                var data = new StatChangeTransitData(attacker, buffData.stat, buffData.isIncreasing, buffData.amount);
                yield return ExecuteSequentialStatChange(data);
            }
            else
            {
                if (multiTargets != null)
                {
                    foreach (var enemy in multiTargets)
                    {
                        yield return HandleStatChange(enemy, buffData.stat, buffData.isIncreasing, buffData.amount);
                        yield return _dialogueHandler.AwaitAllDialogue();
                    }
                }
                else
                {
                    yield return HandleStatChange(victim, buffData.stat, buffData.isIncreasing, buffData.amount);
                }
            }
        }
        _processingOrder = false;
    }
    
    private IEnumerator HandleStatChange(BattleParticipant enemy,Stat stat, bool isIncreasing,int changeAmount)
    {
        if (!enemy.canBeDamaged)
        {
            _dialogueHandler.DisplayBattleInfo(enemy.Pokemon.pokemonDisplayName + " protected itself");
        }
        else if (enemy.ProtectedFromStatChange(isIncreasing))
        {
            _dialogueHandler.DisplayBattleInfo(enemy.Pokemon.pokemonDisplayName + " is protected by Mist!");
        }
        else
        {
            var data = new StatChangeTransitData(enemy, stat, isIncreasing,changeAmount);
            yield return ExecuteSequentialStatChange(data);
        }
    }
    /// <summary>
    /// Sequentially complete stat change operation with optional visuals and result dialogue
    /// </summary>
    public IEnumerator ExecuteSequentialStatChange(StatChangeTransitData data,bool displayVisuals=true)
    {
        bool awaitingStatChange = true;
        bool canDisplayVisual = false;

        _battleOperations.OnStatChangeApplied += GetResult;
        
        BeginStatChangeOperation(data);
        
        yield return new WaitUntil(() => !awaitingStatChange);
        if (canDisplayVisual)
        {
            yield return _battleVisualsHandler.SelectStatChangeVisuals(data.stat,data.isIncreasing,data.receiver);
            yield return _dialogueHandler.AwaitAllDialogue();
        }
        yield break;
        void GetResult(StatChangeOperationData result)
        {
            _battleOperations.OnStatChangeApplied -= GetResult;
            if(displayVisuals)
            {
                canDisplayVisual = !result.finalStatData.isAtLimit;
                _dialogueHandler.DisplayBattleInfo(result.resultMessage);
            }
            awaitingStatChange = false;
        }
    }
    /// <summary>
    /// Complete stat change operation with no visuals or result dialogue
    /// </summary>
    public void InitiateStatChange(StatChangeTransitData data)
    {
        BeginStatChangeOperation(data);
    }
    private void BeginStatChangeOperation(StatChangeTransitData data)
    {
        var unModifiedStats = data.receiver.statData;
        var affectedPokemon = data.receiver.Pokemon;
        switch (data.stat)
        {
            case Stat.Defense:
                affectedPokemon.defense = GetUpdatedStat(unModifiedStats.defense,data);
                break;
            case Stat.Attack:
                affectedPokemon.attack = GetUpdatedStat(unModifiedStats.attack,data);
                break;
            case Stat.SpecialDefense:
                affectedPokemon.specialDefense = GetUpdatedStat(unModifiedStats.spDef,data);
                break;
            case Stat.SpecialAttack:
                affectedPokemon.specialAttack = GetUpdatedStat(unModifiedStats.spAtk,data);
                break;
            case Stat.Speed:
                affectedPokemon.speed = GetUpdatedStat(unModifiedStats.speed,data);
                break;
            case Stat.Accuracy:
                affectedPokemon.accuracy = GetUpdatedStat(unModifiedStats.accuracy,data);
                break;
            case Stat.Evasion:
                affectedPokemon.evasion = GetUpdatedStat(unModifiedStats.evasion,data);
                break;
            case Stat.Crit:
                affectedPokemon.critChance = GetUpdatedStat(unModifiedStats.crit,data);
                break; 
        }
    }
    public void RefreshStat(Stat stat, BattleParticipant receiver)
    {
        var statChangeData = new StatChangeTransitData(receiver, stat, true, 0);
        InitiateStatChange(statChangeData);
    }

    private float GetUpdatedStat(float unmodifiedStatValue, StatChangeTransitData data)
    {
        var result = _battleOperations.AttemptStatChangeOperation(data);
        if(result.finalStatData.stage == 0)
        {
            //remove because it's neutral, but still return that neutral stat value
            data.receiver.Pokemon.statModifiers.RemoveAll(s => s.stat == data.stat);
        }
        //stat stage modifiers
        var updatedStat= ModifyStatValue(data.stat, unmodifiedStatValue, result.finalStatData.stage);
        //Ability modifiers
        float statAfterAbilityModifiers = Mathf.FloorToInt(data.receiver.abilityHandler.AccountForStatChange(data.stat,updatedStat));
        OnStatModified?.Invoke(data.receiver,StatChangeModifier.Ability,data.stat,updatedStat,statAfterAbilityModifiers);
        //held items
        float statAfterHeldItemModifiers = Mathf.FloorToInt(data.receiver.heldItemHandler.AccountForStatChange(data.stat, statAfterAbilityModifiers));
        OnStatModified?.Invoke(data.receiver,StatChangeModifier.HeldItem,data.stat,statAfterAbilityModifiers,statAfterHeldItemModifiers);
        //Status Effects
        float statAfterStatusEffectModifiers = Mathf.FloorToInt(data.receiver.statusHandler.AccountForStatChange(data.stat,statAfterHeldItemModifiers));
        OnStatModified?.Invoke(data.receiver,StatChangeModifier.StatusEffect,data.stat,statAfterHeldItemModifiers,statAfterStatusEffectModifiers);
            
        return statAfterStatusEffectModifiers;
    }

    private float ModifyStatValue(Stat stat, float unmodifiedStatValue ,int stage)
    {
        switch (stat)
        {
            case Stat.Accuracy:
            case Stat.Evasion:
                return Mathf.FloorToInt(unmodifiedStatValue * _accuracyAndEvasionLevels[stage+6]);
            case Stat.Crit:
                return _critLevels[stage];
            default:
                return Mathf.FloorToInt(unmodifiedStatValue * _statLevels[stage+6]); 
        }
    }
    public void AddFieldDamageModifier(OnFieldDamageModifier newFieldModifier)
    {
        _onFieldDamageModifiers.Add(newFieldModifier);
    }
    public void RemoveFieldDamageModifier(DamageModifierSource source)
    {
        _onFieldDamageModifiers.RemoveAll(m=>m.modifierInfo.modifierSource == source);
    }
    public bool FieldDamageSourceExists(DamageModifierSource source)
    {
       return _onFieldDamageModifiers.Any(m=>m.modifierInfo.modifierSource == source);
    }
}

public enum DamageSource{Normal,Burn,Poison,Special}