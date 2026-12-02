using System;
using System.Collections;
using UnityEngine;

[Serializable]
public class HeldItemHandler
{
    private MoveSequenceHandler _moveUsageHandler;
    private DialogueHandler _dialogueHandler;
    private BattleHandler _battleHandler;
    /// <summary>
    /// Stat -> initial stat value -> final stat value
    /// </summary>
    public event Func<Stat,float, float> OnStatModified;
    public BattleParticipant participant;
    
    public HeldItemHandler(ServiceContainer container,BattleParticipant parentParticipant)
    {
        _dialogueHandler = container.Resolve<DialogueHandler>();
        _moveUsageHandler = container.Resolve<MoveSequenceHandler>();
        _battleHandler = container.Resolve<BattleHandler>();
        participant = parentParticipant;
    }
    public float AccountForStatChange(Stat statToModify,float initialStat)
    {
        return OnStatModified?.Invoke(statToModify, initialStat) ?? initialStat;
    }
    public void SetHeldItemEffect()
    {
        if (!participant.Pokemon.hasItem) return;
        var heldItem = participant.Pokemon.heldItem;
        if (!heldItem.canBeUsedInBattle) return;
        if (heldItem.isHeldItem)
        {
            ResolveItemLogic(heldItem);
        }
    }
    private void ResolveItemLogic(Item heldItem)
    {
        var type = heldItem.GetDynamicModule<BattleHeldItemTypeInfo>().heldItemType;
        switch (type)
        {
            case BattleHeldItem.ChoiceBand:
            {
                OnStatModified += AccountForChoiceBand;
                _battleHandler.OnSwitchOut += RemoveOnSwitchOut;
                _moveUsageHandler.RefreshStat(Stat.Attack, participant);
                _moveUsageHandler.OnMoveHit += LockFirstSuccessfulMove;
                break;
                void LockFirstSuccessfulMove(BattleParticipant attacker,BattleParticipant victim,Move moveUsed,float finalDamage)
                {
                    if (attacker.participantKey != participant.participantKey) return;
                    _moveUsageHandler.OnMoveHit -= LockFirstSuccessfulMove;
                    participant.currentMoveLock = new MoveLockData { moveLocked = true,moveToLock = moveUsed.moveName};
                }
                void RemoveOnSwitchOut(BattleParticipant switchOutParticipant)
                {
                    if (participant.participantKey != switchOutParticipant.participantKey) return;
                    _battleHandler.OnSwitchOut -= RemoveOnSwitchOut;
                    OnStatModified -= AccountForChoiceBand;
                    participant.currentMoveLock.moveLocked = false;
                    participant.currentMoveLock.moveToLock = string.Empty;
                }
                float AccountForChoiceBand(Stat statToModify, float initialStat)
                {
                    if (statToModify == Stat.Attack)
                    {
                        return initialStat * 1.5f;
                    }
                    return initialStat;
                }
            }
        }
    }
    public IEnumerator CheckForConsumableItem()
    {
        if (!participant.Pokemon.hasItem) yield break;
        
        var heldItem = participant.Pokemon.heldItem;
        if (heldItem.isHeldItem)
        {
            //this method is only for consumables
            yield break;
        }
        
        if (heldItem.quantity <= 0)
        {
            participant.Pokemon.RemoveHeldItem(); yield break; 
        }
        if (!heldItem.canBeUsedInBattle) yield break;
        
        switch (heldItem.itemType)
        {
            case ItemType.Berry:
                yield return DetermineBerryEffect(heldItem);
                break;
            case ItemType.HealHp:
                yield return CheckHealCondition(heldItem);
                break;
            case ItemType.Status:
                yield return HealStatusCondition(heldItem,false);
                break;
        }
        yield return _dialogueHandler.AwaitAllDialogue();
    }

    private IEnumerator DetermineBerryEffect(Item heldItem)
    {
        var berryInfo = heldItem.GetDynamicModule<BerryInfoModule>();
        switch (berryInfo.berryType)
        {
            case  Berry.HpHeal:
                yield return CheckHealCondition(heldItem);
                break;
            case  Berry.StatusHeal:
                yield return HealStatusCondition(heldItem,false);
                break;
            case  Berry.FullStatusHeal:
                yield return HealStatusCondition(heldItem,true);
                break;
            case  Berry.ConfusionHeal:
                yield return CheckIfConfused(heldItem);
                break;
        }
    }
    private IEnumerator CheckHealCondition(Item heldItem)
    {
        if(participant.Pokemon.hp >= participant.Pokemon.maxHp/2f) yield break;

        heldItem.quantity--;
        yield return GetHealing(heldItem);
    }    
    private IEnumerator HealStatusCondition(Item heldItem,bool fullHeal)
    {
        if (!fullHeal)
        {
            if(participant.Pokemon.statusEffect==StatusEffect.None)yield break;
            
            var statusInfo = heldItem.GetDynamicModule<StatusHealInfoModule>();
            
            var curableStatus = statusInfo.statusEffect;
        
            if (curableStatus == StatusEffect.Poison &&
                participant.Pokemon.statusEffect == StatusEffect.BadlyPoison)
            {//antidote heals all poison
                curableStatus = StatusEffect.BadlyPoison;
            }
            if (participant.Pokemon.statusEffect != curableStatus)
            { 
                yield break;
            }
        }
        else
        {
            if(!participant.isConfused)yield break;
        }
        participant.statusHandler.RemoveStatusEffect(fullHeal);
        participant.RefreshStatusEffectImage();
        _dialogueHandler.DisplayBattleInfo($"{participant.Pokemon.pokemonDisplayName}'s {heldItem.itemName} healed it");
        heldItem.quantity--;
    }
    private IEnumerator CheckIfConfused(Item heldItem)
    {
        if(!participant.isConfused) yield break;

        _dialogueHandler.DisplayBattleInfo($"{participant.Pokemon.pokemonDisplayName}'s {heldItem.itemName} healed its confusion");
        participant.isConfused = false;
    }
    private IEnumerator GetHealing(Item heldItem)
    { 
        _dialogueHandler.DisplayBattleInfo($"{participant.Pokemon.pokemonDisplayName}'s {heldItem.itemName} healed it");
        var healEffect = heldItem.GetDynamicModule<EffectValueInfo>().effectValue;
        _moveUsageHandler.HealthGainDisplay(healEffect,participant.pokemonState);
        yield return _moveUsageHandler.AwaitHealthGainDisplay();
    }
 
}
