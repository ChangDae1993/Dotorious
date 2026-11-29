# 도토리 플레이어

본편의 AcornCampaign 씬은 `Prefabs/Player/AcornPlayer.prefab`과 `Definitions/AcornPlayer.asset`을 사용합니다. 프롤로그는 같은 컨셉의 스프라이트로 걷기와 대시를 연출합니다.

| 키 | 행동 |
| --- | --- |
| ← / → | 좌우 이동 |
| C | 점프 |
| Z | 잽 → 크로스 → 어퍼컷 3연타 |
| X | 도토리 던지기 |
| Shift | 짧게 눌렀다 놓으면 회피, 방향키와 함께 누르고 있으면 달리기 |
| V (1장 표식 근처) | 씨앗지기에게 배운 뒤 노란 씨앗에서 땅굴을 타고 반대편으로 튀어 오릅니다. 보라색 덩굴에는 후킹으로 올라갑니다. 두 표식이 겹치면 ↑를 누른 채 V로 후킹합니다. |
| V / B / N | 기본 배치 순서대로 강공격, 뿌리 꿰뚫기, 도토리 돌진 기술 |
| 1 / 2 / 3 | 가방의 소모품 사용 |
| I | 가방 열기·닫기 |

가방에서는 좌우 방향키로 탭을 바꾸고 아래 방향키로 항목에 들어갑니다. 방향키로 항목을 고른 뒤 Z로 결정하거나 X로 돌아갑니다. 기술 탭에서 V·B·N 배치를 바꾸고 X 투척을 비롯한 기술을 강화할 수 있습니다.

AllinOneEditor의 Player 탭에서 **지정점 이동 기술**을 열면 이 표식에 사용할 키, 사거리, 땅굴의 깊이와 시간, 출구 피해, 후킹 속도를 조절할 수 있습니다. 두 표식의 프리팹과 월드 좌표는 캠페인 진행 EventSO인 `Journey.asset`에 있습니다.

## 수정

Window → FrameWork → AllinOneEditor의 Player 탭에 Definitions/AcornPlayer.asset 또는 프리팹을 드래그합니다. 공격 목록에서 키, 피해, 준비/판정/회복/재사용 시간과 공격 방식을 수정하고 Modify를 누릅니다. 기존 애니메이션 클립 연결은 유지됩니다.

- Melee: 기존 근접 공격.
- GrowingThrust: 공격 거리까지 판정이 자라며 여러 적을 공격합니다.
- Projectile: 속도, 수명, 반경, 중력을 사용하며 지형에서 사라집니다. 근접 판정을 동시에 만들지 않습니다.
- Dash: 지속시간 동안 지정 속도로 돌진합니다. 지형을 통과하지 않습니다.
- 연출 프리팹: SpriteRenderer + ObjectSkillVisual2D. frames에 순서대로 스프라이트를 넣습니다. 나무의 모든 프레임은 같은 사각형 크기와 왼쪽 기준 피벗을 사용합니다. 연출이 없어도 피해 판정은 동작합니다.

JSON/AcornPlayer.json에서 동일 설정을 가져오거나 내보낼 수 있습니다. 이미지/프리팹 에셋도 함께 복사해야 GUID 또는 동일 경로로 복구됩니다.

## 모션

Resources/Art/AcornPlayer/AcornMotions.png에는 대기, 걷기, 달리기, 점프, 잽, 강공격, 뿌리, 투척, 돌진, 피격·사망을 담은 60프레임이 있습니다. 새 도토리 전사 원화에 맞춘 256×200 셀을 사용합니다. 발이 콜라이더 바닥에 맞도록 전 프레임의 피벗을 고정했습니다. 대화용 얼굴은 같은 폴더의 HeroPortrait.png입니다.

AcornCombo.png에는 크로스와 어퍼컷 동작이 각각 6프레임씩 들어 있습니다. AcornPlayer.controller에서 두 동작을 첫 번째 공격의 두 번째·세 번째 콤보 상태에 연결합니다. 6번째 공격 슬롯은 피해량 0인 회피입니다. 플레이어 프리팹의 CampaignFighter에서 입력 유예 시간, 회피 보호 시간, 마무리 추가 피해, 적에게 접근하는 거리, 가속·방향 전환 속도를 조정할 수 있습니다.

## 맵 이동 로딩

EventSO의 MoveObject에서 `맵 이동 로딩`을 켜고 `로딩 화면 시간 (초)`를 2로 설정합니다. Stage1_Portal1 예시에 적용합니다. 일반 MoveObject는 기존처럼 로딩 없이 실행됩니다.

LoadingScreen.prefab은 FrameWork/Presentation/Prefabs에 있습니다. 검은 배경, 금색 Tip, Spinner를 직접 꾸밀 수 있습니다. LoadingScreenCanvas의 tips 배열에서 도움말을 수정합니다. 표시 시간 동안 게임 시간이 정지하고, 실제 시간으로 2초를 기다린 뒤 복구합니다. 이동 Duration이 더 길면 이동이 끝날 때까지 화면과 다음 Phase를 유지합니다. 취소 시에도 화면과 정지를 해제합니다.
