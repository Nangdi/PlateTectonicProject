using System.Collections;
using System.Collections.Generic;
using Unity.VisualScripting;
using UnityEngine;

public class SceneManager : MonoBehaviour
{
    [SerializeField]
    private LeapMouseCursor player1_cursor;
   

    [SerializeField]
    private LeapMouseCursor player2_cursor;

    [SerializeField]
    private GameObject standbyScreen;
    [SerializeField]
    private GameObject tutorialScreen;
    private bool isTutorialActive;
    public static SceneManager sceneManager;
    private void Awake()
    {
        sceneManager = this;
    }
    private void Update()
    {
        // 플레이어별 Gemini 2 에 손이 몇 개 들어왔는지 (Leap 의 CurrentFrame.Hands.Count 대신)
        int hands1 = player1_cursor.HandCount;
        int hands2 = player2_cursor.HandCount;
        float mouseX = Input.GetAxis("Mouse X");
        float mouseY = Input.GetAxis("Mouse Y");
        bool IsMouseActivity = (mouseX != 0 || mouseY != 0);
        if (hands1 > 0 || IsMouseActivity)
        {
            if (!player1_cursor.gameObject.activeSelf)
            {
                if (player2_cursor.actionState == ActionState.Off)
                {
                    if (!isTutorialActive)
                    {

                        StartCoroutine(ShowTutorialThenDeactivate(player1_cursor));
                    }
                    //SetActiveStandbyScreen(false);
                    //SetActivePlayer(player1_cursor);

                }
                //else
                //{
                //    SetActiveStandbyScreen(false);
                //    SetActivePlayer(player1_cursor);
                //}
                SetActiveStandbyScreen(false);
                SetActivePlayer(player1_cursor);
            }
        }
        if (hands2 > 0 )
        {
            if (!player2_cursor.gameObject.activeSelf)
            {
                if (player1_cursor.actionState == ActionState.Off)
                {
                    if (!isTutorialActive)
                    {

                        StartCoroutine(ShowTutorialThenDeactivate(player2_cursor));
                    }
                    //SetActiveStandbyScreen(false);
                    //SetActivePlayer(player2_cursor);

                }
                //else
                //{

                //    SetActiveStandbyScreen(false);
                //    SetActivePlayer(player2_cursor);
                //} 
                SetActiveStandbyScreen(false);
                SetActivePlayer(player2_cursor);
            }
          
          

        }
        if (player1_cursor.actionState ==ActionState.Off && player2_cursor.actionState == ActionState.Off)
        {
            //대기화면 키기
            SetActiveStandbyScreen(true);
        }

    }
    public void SetActiveStandbyScreen(bool IsActive)
    {
        if(standbyScreen.activeSelf == !IsActive)
        {
            standbyScreen.SetActive(IsActive);
        }
    }
    private void SetActivePlayer(LeapMouseCursor player)
    {
        player.gameObject.SetActive(true);
        AudioManager.instance.Play("enterHand");
        player.UpdateCursorState(ActionState.Idle);
    }
    private IEnumerator ShowTutorialThenDeactivate(LeapMouseCursor player)
    {
        isTutorialActive = true;  // 튜토리얼이 실행 중임을 표시

        // 대기 화면 비활성화
        SetActiveStandbyScreen(false);
        SetActivePlayer(player);
        // 튜토리얼 화면 활성화
        tutorialScreen.SetActive(true);

        // 5초 대기
        yield return new WaitForSeconds(10f);

        // 튜토리얼 화면 비활성화
        
        tutorialScreen.SetActive(false);

        isTutorialActive = false;  // 튜토리얼이 종료됨을 표시
    }

}
