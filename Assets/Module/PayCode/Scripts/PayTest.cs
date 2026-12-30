using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using PayCode;
using System;

public class PayTest : MonoBehaviour
{
    private void Awake()
    {
        PayManager.Instance.Init(Config.ProgramConfig.Instance.programData.费用);
        PayEvent.payevent += Payevent;
    }

    private void Payevent()
    {
        Debug.Log("付款成功，开始游戏");
    }

    // Update is called once per frame
    void Update()
    {
        if(Input.GetKeyDown(KeyCode.Q))
        {
            PayManager.Instance?.Open();
        }

        if(Input.GetKeyDown(KeyCode.W))
        {
            PayManager.Instance?.Hide();
        }
    }

    private void OnDestroy()
    {
        PayEvent.payevent -= Payevent;
    }
}
