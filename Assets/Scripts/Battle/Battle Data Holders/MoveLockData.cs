using System;

[Serializable]
public class MoveLockData
{
    public string moveToLock;
    public bool moveLocked;
    //This will likely be expanded in future when more 
    //complex move restriction mechanisms are introduced
}