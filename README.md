# Dotorious

도토리 전사 도트가 사라진 우물지기와 숲을 파괴한 기계의 흔적을 쫓는 한국어 2D 액션 어드벤처입니다. 겨울 마을의 프롤로그에서 시작해 다섯 장을 진행합니다. 보스를 쓰러뜨린 뒤 내리는 선택과 도중의 사망 기록이 엔딩에 반영됩니다.

## 실행

Unity Hub에서 `DOtorious` 폴더를 Unity `6000.5.8f1`로 열고 `Assets/Scenes/Dotorious_SB002_SB006.unity`에서 Play를 누르세요. 타이틀의 **새 게임**은 프롤로그부터 시작합니다. 캠페인에 진입하면 현재 지역이 저장되며, 다음 실행 때 **이어하기**로 돌아올 수 있습니다.

| 조작 | 프롤로그 | 캠페인 |
| --- | --- | --- |
| 이동과 점프 | ←/→로 이동, C로 점프 | ←/→로 이동, C로 점프 |
| 구르기와 대시 | 주민을 만난 뒤 Shift 짧게 눌렀다 놓으면 구르기, 길게 누른 채 움직이면 대시 | Shift를 짧게 눌렀다 놓으면 구르기, 길게 누른 채 움직이면 대시 |
| 상호작용과 대화 | Z로 말 걸기, Z 또는 X로 다음 대사 | 안내가 뜬 곳에서 Z/X로 조사·대화, 방향키로 선택지 이동 |
| 전투 | 집 앞의 첫 기계로 이어짐 | Z로 기본 공격과 3연타. 체력 바 아래에 장착한 기술의 키와 재사용 시간이 표시됩니다. |
| 회피 반격 | — | 적의 공격이 닿기 직전에 Shift를 짧게 눌렀다 놓으세요. 반격 표시가 켜지면 Z로 돌아서서 칩니다. |
| 공중 연계 | — | ↑+Z로 적을 띄우고 C로 추격합니다. 공중에서 Z로 한 번 더 때리고 ↓+Z로 내려찍습니다. |
| 기술 연계 | — | Z가 맞은 직후 V·B·X·N 중 사용 가능한 기술로 이어가면 피해가 1 늘어납니다. 회피로 빠져나올 수도 있습니다. |
| 로프 | — | 고리가 강조될 때 V로 걸기, V를 다시 눌러 놓기, C로 차고 나가기. V를 유지하면 다음 고리로 연속 이동합니다. |
| 메뉴 | 타이틀에서 새 게임·이어하기·설정. X 또는 Esc로 설정 닫기 | I로 가방 열기, 방향키로 이동, Z로 선택, X로 돌아가기. 1·2·3으로 빠른 아이템 사용. Esc로 가방 닫기 또는 일시 정지 |

## AllinOneEditor에서 편집

Unity 메뉴에서 **Window → FrameWork → AllinOneEditor**를 여세요.

| 탭 | 편집 대상 |
| --- | --- |
| Event | `Assets/Events/EventSO/Story`에 프롤로그 연출이 있습니다. `Assets/Events/EventSO/Campaign`에서 각 장의 대사, 버섯 갈림길, 보스의 처분과 엔딩을 편집합니다. |
| Event | 기본 대사의 **Normal Speech**는 줄마다 설정한 시간 동안 입력을 기다린 뒤 새 입력으로 넘어갑니다. 진행 키 목록의 **+ / −**로 키를 추가하거나 삭제할 수 있습니다. 초상화 대사도 **Normal** 진행 방식을 선택할 수 있습니다. |
| Event | `Assets/Events/EventSO/Settings/CampaignEconomy.asset`의 SetGlobals 값으로 경험치, 골드, 드롭, 강화 및 상점 가격을 조정합니다. |
| Event | `Assets/Events/EventSO/Settings`의 `CameraFeelSetup.asset`에서 시선 이동과 속도 효과를, `ImpactRules.asset`에서 명중 순간의 연출을 조정합니다. |
| Event | `Assets/Events/EventSO/Audio`의 `Music`과 `Effects`에서 곡이나 효과음을 교체하고 음량을 조정합니다. `Pulse` 트랙은 같은 이름의 탐색곡과 마디 길이를 맞춘 일반 전투용 타악기입니다. |
| Player · Monster | `Assets/Player`와 `Assets/Enemies`에서 도트 또는 적의 프리팹을 열어 공격, 체력, 입력 및 AI 규칙을 수정합니다. |
| Map | `Assets/Campaign/Maps/Drafts`의 `.mapdraft`를 열어 지형을 편집합니다. `Assets/GeneratedMaps/Campaign`에 캠페인이 사용하는 지형 프리팹이 있습니다. |

`Assets/Events/EventSO/Stages`의 각 스테이지 에셋이 지형, 배경, 적 배치와 도착·조사·전투 후 EventSO를 연결합니다. `Assets/Events/EventSO/Settings/Journey.asset`에서 이 연결 순서와 대체 버섯 보스 방을 볼 수 있습니다. 세 엔딩의 화면 프리팹은 `Assets/Campaign/Endings`에서 수정할 수 있습니다.

지역곡·보스곡·엔딩곡은 이 게임을 위해 작곡했습니다. 악기 음색은 S. Christian Collins의 GeneralUser GS를 사용했습니다. [악기 제작자 및 라이선스](https://github.com/mrbumpy409/GeneralUser-GS/blob/main/documentation/LICENSE.txt)
