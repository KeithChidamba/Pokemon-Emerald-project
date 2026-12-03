using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
[Serializable]
public class SelectableUI
{
    public GameObject uiObject;
    public Action eventForUi;
    public bool canBeSelected;
    public SelectableUI(GameObject ui, Action eventForUi,  bool canBeSelected)
    {
        uiObject = ui;
        this.eventForUi = eventForUi;
        this.canBeSelected = canBeSelected;
    }
    public SelectableUI(GameObject ui, Action eventForUi)
    {
        uiObject = ui;
        this.eventForUi = eventForUi;
        canBeSelected = true;
    }
    public SelectableUI(GameObject ui)
    {
        uiObject = ui;
        eventForUi = null;
        canBeSelected = true;
    }
    public SelectableUI()
    {
        uiObject = null;
        eventForUi = null;
        canBeSelected = true;
    }
}
