using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class BattleVisuals : MonoBehaviour,IInjectable
{
    public Animator playerBattleAnimator;
    public Animator swapOutAnimator;
    public GameObject pokeballImage;
    private Vector2 _defaultParticipantImageSize;
    private Dictionary<int,int> _enemyPokeballXPositions = new()
    {
        {2,330},
        {1,250},
        {3,155}
    };
 
    public Sprite[] statChangeSprites;
    private Dictionary<Stat, Sprite> statChangeVisuals = new();

    public  static readonly float OutOfViewDistance = 600f;
    public  static readonly float OutOfViewFaintDistance = 400f;
    
    private List<Coroutine> _activeSlideCoroutines = new();
    
    private DialogueHandler _dialogueHandler;
    private BattleHandler _battleHandler;
    
    public void Inject(ServiceContainer container)
    {
        _dialogueHandler = container.Resolve<DialogueHandler>();
        _battleHandler = container.Resolve<BattleHandler>();
        gameObject.SetActive(true);
    }

    public void OnInject()
    {
        _battleHandler.OnBattleEnd += ResetAfterBattle;
        _defaultParticipantImageSize = _battleHandler.GetParticipant(BattleParticipantKey.Player).pokemonImage.rectTransform.sizeDelta;
        statChangeVisuals.Add(Stat.Attack,statChangeSprites[0]);
        statChangeVisuals.Add(Stat.Defense,statChangeSprites[1]);
        statChangeVisuals.Add(Stat.Speed,statChangeSprites[2]);
        statChangeVisuals.Add(Stat.SpecialAttack,statChangeSprites[3]);
        statChangeVisuals.Add(Stat.SpecialDefense,statChangeSprites[4]);
        statChangeVisuals.Add(Stat.Accuracy,statChangeSprites[5]);
        statChangeVisuals.Add(Stat.Evasion,statChangeSprites[6]);
        statChangeVisuals.Add(Stat.Multi,statChangeSprites[7]);
    }
    
    public IEnumerator SelectStatChangeVisuals(Stat statChanged,bool increased,BattleParticipant participant)
    {
        SoundManager.Play(increased? SfxId.StatIncrease:SfxId.StatDecrease);
        if (statChanged == Stat.Crit)
        {
            yield break;
        }
        List<(Image img,Vector2 pos)> statChangeImages = new();
        for(int i =0; i < 3;i++)
        {
            var visualImages = participant.pokemonImage.transform.GetChild(i).GetComponent<Image>();
            statChangeImages.Add(new(visualImages,visualImages.rectTransform.anchoredPosition));
            statChangeImages[i].img.sprite = statChangeVisuals[statChanged];
            statChangeImages[i].img.gameObject.SetActive(true);
        }
        yield return new WaitForSeconds(0.05f);
        
        float speed = 300f;
        for (int i = 0; i < statChangeImages.Count; i++)
        {
            RectTransform rect = statChangeImages[i].img.rectTransform;
            Vector2 basePos = statChangeImages[i].pos;

            Vector2 topPos = basePos + Vector2.up * (0.5f * rect.rect.height);
            Vector2 target = basePos + Vector2.down * (0.5f * rect.rect.height);
            var c = StartCoroutine(SlideRect(rect, topPos, target, speed));
            _activeSlideCoroutines.Add(c);

            if ((i+1) % 2 == 0) yield return new WaitForSeconds(0.33f);
        }

        yield return new WaitForSeconds(0.5f);
        
        foreach (var c in _activeSlideCoroutines)
            if (c is not null) StopCoroutine(c);
        
        _activeSlideCoroutines.Clear();
        foreach (var image in statChangeImages)
        {
            image.img.gameObject.SetActive(false);
            image.img.rectTransform.anchoredPosition = image.pos;
        }
        yield return null;
    }

    public IEnumerator DisplayConfusionVisuals(BattleParticipant participant)
    {
        var rect = participant.statusAnimationHandler.GetImageRect;
        participant.pokemonImage.GetComponent<Canvas>().overrideSorting = true;
        
        var start = new Vector2(participant.pokemonImage.rectTransform.anchoredPosition.x - (participant.pokemonImage.rectTransform.rect.width*0.5f)
            , participant.pokemonImage.rectTransform.anchoredPosition.y+30f);
        participant.statusAnimationHandler.PlayConfusionAnimation();
        
        for (int i = 0; i < 2; i++)
        {
            var target = new Vector2(participant.pokemonImage.rectTransform.anchoredPosition.x + (participant.pokemonImage.rectTransform.rect.width*0.5f)
                , participant.pokemonImage.rectTransform.anchoredPosition.y+30f);
           if (i > 0)
           {
               yield return SlideRect(rect,target,start,200f);
           }
           else
           {
               yield return SlideRect(rect,start,target,200f);
           }
        }
        participant.pokemonImage.GetComponent<Canvas>().overrideSorting = false;
    }

    public IEnumerator DisplayStatusEffectVisuals(BattleParticipant participant)
    {
        var rect = participant.statusAnimationHandler.GetImageRect;
        rect.anchoredPosition = participant.pokemonImage.rectTransform.anchoredPosition;
        var imagePos = participant.pokemonImage.rectTransform.anchoredPosition;
        var imageRectDimensions = participant.pokemonImage.rectTransform.rect;
        
        if (participant.Pokemon.statusEffect == StatusEffect.Sleep)
        {
            var start = new Vector2(imagePos.x,
                imagePos.y + imageRectDimensions.height*0.5f);
            
            var target = new Vector2(imagePos.x - imageRectDimensions.width * 0.25f
                , imagePos.y + imageRectDimensions.height);
            
            participant.statusAnimationHandler.PlayStatusEffectAnimation();
            yield return SlideRect(rect,start,target,165f);
            yield return SlideRect(rect,start,target,165f);
            participant.statusAnimationHandler.PlayEmptyAnimation();
        }
        else 
        if (participant.Pokemon.statusEffect == StatusEffect.Paralysis)
        {
            var imageRect = participant.pokemonImage.rectTransform;
            rect.anchoredPosition = imageRect.anchoredPosition;
            var movementSpeed = 200f;
            var startPos = imageRect.anchoredPosition;
            var target = new Vector2(imageRect.anchoredPosition.x + 10f, imageRect.anchoredPosition.y);
            
            participant.statusAnimationHandler.PlayStatusEffectAnimation();
            SoundManager.Play(SfxId.StatusParalysis);
            
            yield return SlideRect(imageRect, startPos, target, movementSpeed);
            target = new Vector2(startPos.x - 20f, imageRect.anchoredPosition.y);
            yield return SlideRect(imageRect, imageRect.anchoredPosition, target, movementSpeed);
            target = new Vector2(startPos.x, imageRect.anchoredPosition.y);
            yield return SlideRect(imageRect, imageRect.anchoredPosition, target, movementSpeed);
            yield return new WaitForSeconds(0.25f);
        }
        else
        {
            participant.statusAnimationHandler.PlayStatusEffectAnimation();
            yield return new WaitForSeconds(1.75f);
        }
    }
    
    public IEnumerator DisplayDamageTakenVisual(DamageDisplayData data)
    {
        BattleParticipant participant = data.affectedParticipant;
        DamageSource damageSource = data.damageSource;
        
        if(damageSource == DamageSource.Normal)
        {
            PlayEffectivenessSound(data.effectivenessScore);
            for (int i = 0; i < 4; i++)
            {
                yield return new WaitForSeconds(0.2f);
                participant.pokemonImage.color = new Color(0, 0, 0, 0);
                yield return new WaitForSeconds(0.2f);
                participant.pokemonImage.color = Color.white;
            }
        }
        if (damageSource == DamageSource.Poison)
        {
            SoundManager.Play(SfxId.StatusPoison);
            Color startColor = Color.white;
            Color endColor = new Color(0.29f, 0f, 0.51f);
            float elapsed = 0f;
            var duration = 1f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                participant.pokemonImage.color = Color.Lerp(startColor, endColor, t);
                yield return null;
            }
            elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration / 2f);
                participant.pokemonImage.color = Color.Lerp(endColor, startColor, t);
                yield return null;
            }
            participant.pokemonImage.color = startColor;
            yield return new WaitForSeconds(0.5f);
        }
        if (damageSource == DamageSource.Burn)
        {
            var rect = participant.statusAnimationHandler.GetImageRect;
            var start = new Vector2(participant.pokemonImage.rectTransform.anchoredPosition.x -
                                    (participant.pokemonImage.rectTransform.rect.width*0.5f)
                , participant.pokemonImage.rectTransform.anchoredPosition.y+20f);
           
            var target = new Vector2(participant.pokemonImage.rectTransform.anchoredPosition.x +
                                     (participant.pokemonImage.rectTransform.rect.width*0.5f)
                , participant.pokemonImage.rectTransform.anchoredPosition.y+20f);
       
            participant.statusAnimationHandler.PlayStatusEffectAnimation();
            SoundManager.Play(SfxId.StatusBurn);
            yield return StartCoroutine(SlideRect(rect,start,target,165f));
        }
    }
    private void PlayEffectivenessSound(float typeEffectiveness)
    {
        if (Mathf.FloorToInt(typeEffectiveness) == 1)
        {
            SoundManager.Play(SfxId.HitNormal);
            return;
        }
        SoundManager.Play(typeEffectiveness > 1? SfxId.HitSuperEffective
            :SfxId.HitNotVeryEffective);
    }
    public static IEnumerator SlideRect(RectTransform rect, Vector2 start, Vector2 target, float speed)
    {
        rect.anchoredPosition = start;
        while (Vector2.Distance(rect.anchoredPosition, target) > 0.5f)
        {
            rect.anchoredPosition = Vector2.MoveTowards(rect.anchoredPosition, target, speed * Time.deltaTime);
            yield return null;
        }
    }
    public IEnumerator DisplayPokemonThrow()
    {//wild battle is always single battle
        playerBattleAnimator.gameObject.SetActive(true);
        pokeballImage.SetActive(true);
        var pkmImageRect = _battleHandler.GetParticipant(BattleParticipantKey.Player).pokemonImage.rectTransform;
        var target = new Vector2(pkmImageRect.anchoredPosition.x, pkmImageRect.anchoredPosition.y-pkmImageRect.rect.height);
        yield return StartCoroutine(SlideRect(pkmImageRect, pkmImageRect.anchoredPosition, target, 300f));
        playerBattleAnimator.Play("pokemon catch");
        yield return new WaitForSeconds(1.6f);
        SoundManager.Play(SfxId.BallPullInTrade);
        _battleHandler.GetParticipant(BattleParticipantKey.Enemy).pokemonImage.rectTransform.sizeDelta = new Vector2(0,0);
        yield return new WaitForSeconds(0.5f);
    }
    public IEnumerator DisplayPokemonCatch()
    {
        playerBattleAnimator.gameObject.SetActive(true);
        pokeballImage.SetActive(true);
        playerBattleAnimator.Play("pokeball successful");
        yield return new WaitForSeconds(1.2f);
        pokeballImage.SetActive(false);
    }
    public IEnumerator DisplayPokeballEscape()
    {
        playerBattleAnimator.Play("pokeball escape");
        SoundManager.Play(SfxId.BallOpen);
        yield return new WaitForSeconds(1f);
        _battleHandler.GetParticipant(BattleParticipantKey.Enemy).pokemonImage.rectTransform.sizeDelta = _defaultParticipantImageSize;
        var player = _battleHandler.GetParticipant(BattleParticipantKey.Player);
        player.pokemonImage.rectTransform.sizeDelta = _defaultParticipantImageSize;
        
        var pkmImageRect = player.pokemonImage.rectTransform;
        var target = new Vector2(pkmImageRect.anchoredPosition.x, pkmImageRect.anchoredPosition.y+pkmImageRect.rect.height);
        yield return StartCoroutine(SlideRect(pkmImageRect, pkmImageRect.anchoredPosition, target, 300f));
        pokeballImage.SetActive(false);
        playerBattleAnimator.gameObject.SetActive(false);
    }
    public IEnumerator DisplayPokeballShake()
    {
        SoundManager.Play(SfxId.BallShake);
        playerBattleAnimator.Play("pokeball shake");
        yield return new WaitForSeconds(1.5f);
    }
    
    public IEnumerator DisplayPokemonRelease()
    {
        pokeballImage.SetActive(true);
        playerBattleAnimator.gameObject.SetActive(true);
        playerBattleAnimator.Play("pokemon release");
        yield return new WaitForSeconds(1.6f);
        pokeballImage.SetActive(false);
    }
    public void SendOutEnemyPokemon(BattleParticipant participant)
    {
        int positionIndex;
        int verticalPokeballPos = 300;
        if (_battleHandler.isDoubleBattle)
        {
            positionIndex = (int)participant.GetPartnerKey();
        }
        else
        {
            positionIndex = 1;
        }
        swapOutAnimator.gameObject.SetActive(true);
        swapOutAnimator.GetComponent<RectTransform>().anchoredPosition = new Vector2(_enemyPokeballXPositions[positionIndex],verticalPokeballPos);
        swapOutAnimator.Play("pokemon swap");
        StartCoroutine(DisplayAfterDelay());
        return;
        IEnumerator DisplayAfterDelay()
        {
            yield return new WaitForSeconds(0.6f);
            participant.pokemonImage.rectTransform.sizeDelta = _defaultParticipantImageSize;
            swapOutAnimator.gameObject.SetActive(false);
        }
    }

    public void RevealPokemonAfterWithdraw(BattleParticipant participant,bool intentionalSwitch=true)
    {
        if (!participant.isPlayer)
        {
            participant.pokemonImage.color = Color.white;
        }
        var participantUIRect = participant.participantUI.GetComponent<RectTransform>(); 
        var direction = participant.isPlayer? -OutOfViewDistance : OutOfViewDistance;
        if (!participant.isPlayer && intentionalSwitch)
        {
            direction = 0;
        }
        participantUIRect.anchoredPosition = new Vector2(participantUIRect.anchoredPosition.x+direction,
            participantUIRect.anchoredPosition.y);
        
        participant.participantUI.SetActive(true);
    }
    public IEnumerator RevealPokemonAfterRevive(BattleParticipant participant)
    {
        participant.participantUI.SetActive(true);
        
        var participantUIRect = participant.participantUI.GetComponent<RectTransform>(); 
        var pkmImageRect = participant.pokemonImage.rectTransform;
        var rectHeight = pkmImageRect.rect.height;
        
        pkmImageRect.anchoredPosition = new Vector2(pkmImageRect.anchoredPosition.x, pkmImageRect.anchoredPosition.y + rectHeight);
        
        participantUIRect.anchoredPosition = new Vector2(participantUIRect.anchoredPosition.x,
            participantUIRect.anchoredPosition.y);
        
        yield return null;
    }
    public IEnumerator WithdrawPokemon(BattleParticipant participant)
    {
        var participantUIRect = participant.participantUI.GetComponent<RectTransform>(); 
        var direction = participant.isPlayer? OutOfViewDistance : -OutOfViewDistance;
        var targetForUI = new Vector2(participantUIRect.anchoredPosition.x+direction, participantUIRect.anchoredPosition.y);
        
        yield return SlideRect(participantUIRect,participantUIRect.anchoredPosition, targetForUI, 900f);
        
        if (!participant.isPlayer)
        {
            yield return new WaitForSeconds(0.05f);
            participant.participantUI.SetActive(false);
            yield return new WaitForSeconds(0.25f);
            participant.pokemonImage.color = new Color(0, 0, 0, 0);
        }
    }
    public IEnumerator SendOutPlayerPokemon(BattleParticipant participant)
    {
        playerBattleAnimator.gameObject.SetActive(true);
        pokeballImage.SetActive(true);
        playerBattleAnimator.Play("pokemon release");
        yield return new WaitForSeconds(1.3f);
        participant.pokemonImage.rectTransform.sizeDelta = _defaultParticipantImageSize;
        yield return new WaitForSeconds(0.2f);
        playerBattleAnimator.gameObject.SetActive(false);
    }
    private void ResetAfterBattle()
    {
        pokeballImage.SetActive(false);
        //After wild battle, reset image size in-case of pokeball interaction
        _battleHandler.GetParticipant(BattleParticipantKey.Enemy).pokemonImage.rectTransform.sizeDelta = _defaultParticipantImageSize;
    }
}
