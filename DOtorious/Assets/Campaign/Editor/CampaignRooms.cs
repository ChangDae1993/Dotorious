using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Dotorious.Campaign.Editor
{
    // Geometry uses percentage X and world-space surface height. A | leaves a gap between land masses.
    internal sealed class RoomRecipe
    {
        internal readonly string number, place, cue, after, clue, clueName, enemies, floor, platforms;
        internal readonly int width;
        internal readonly bool boss;
        internal RoomRecipe(string n, string title, int size, string top, string ledges, string mobs,
            string story, string pickup = "", string pickupLabel = "", string finish = "", bool arena = false)
        {
            number=n; place=title; width=size; floor=top; platforms=ledges; enemies=mobs;
            cue=story; clue=pickup; clueName=pickupLabel; after=finish; boss=arena;
        }
        internal IEnumerable<Vector2[]> Segments(string geometry)
        {
            if (string.IsNullOrWhiteSpace(geometry)) yield break;
            foreach (var span in geometry.Split('|'))
            {
                yield return span.Trim().Split(' ').Select(point =>
                {
                    var axis=point.Split(',');
                    return new Vector2(float.Parse(axis[0], CultureInfo.InvariantCulture) * width / 100,
                        float.Parse(axis[1], CultureInfo.InvariantCulture));
                }).ToArray();
            }
        }
        internal float HeightAt(float x, bool includePlatforms = false)
        {
            float top = -1;
            foreach (var span in Segments(floor).Concat(includePlatforms ? Segments(platforms) : Enumerable.Empty<Vector2[]>()))
            {
                for (int i=1; i<span.Length; i++)
                {
                    var a=span[i-1]; var b=span[i];
                    if (x >= a.x && x <= b.x)
                        top = Mathf.Max(top, Mathf.Lerp(a.y,b.y,Mathf.InverseLerp(a.x,b.x,x)));
                }
            }
            return top;
        }
        internal static readonly RoomRecipe[] All =
        {
            new RoomRecipe("1-0","집 앞의 벌목기",17,"0,1 100,1","","Machine","C1_Opening",finish:"C1_Pursuit",arena:true),
            new RoomRecipe("1-1","벌목된 숲 · 입구",26,"0,1 33,1 44,1.7 57,1.7 68,1 100,1","22,3.2 38,3.2 | 56,3.8 71,3.8","WoodMachine AxeSpider","C1_1","Tracks","잘린 그루터기와 바퀴 자국"),
            new RoomRecipe("1-2","벌목된 숲 · 폐자재 길",27,"0,1.2 22,1.2 33,2.35 49,2.35 62,.9 100,.9","6,3.5 18,3.5 | 64,3.25 82,3.25","AxeSpider EmberBeetle","C1_2","Shard","기계의 금속 파편"),
            new RoomRecipe("1-3","벌목된 숲 · 숨은 지도",28,"0,2.25 22,2.25 27,1.2 72,1.2 88,1.8 100,1.8","26,3.6 54,3.6 | 68,3.9 90,3.9","WoodMachine EmberBeetle AxeSpider","C1_3","Map","나무껍질 사이의 지도"),
            new RoomRecipe("1-4","벌목된 숲 · 까마귀 고개",25,"0,.8 16,1.4 34,1.4 42,.65 51,.65 69,2.1 100,2.1","23,3.7 45,3.7 | 71,4.5 89,4.5","EmberBeetle AxeSpider","C1_4","Feather","검은 깃털"),
            new RoomRecipe("1-5","카라카의 벌목장",20,"0,1 100,1","","Karaka","C1_Mid",finish:"C1_AfterMid",arena:true),
            new RoomRecipe("1-6","숲의 작업장",29,"0,.9 24,.9 33,1.75 59,1.75 73,1.1 100,1.1","11,3.4 30,3.4 | 51,4.1 65,4.1 | 78,3.35 92,3.35","SawBeaver RedBeetle EmberBeetle","C1_6","Glove","검은 작업 장갑"),
            new RoomRecipe("1-7","숲의 운반로",25,"0,1.2 30,1.2 39,2.1 62,2.1 78,.85 100,.85","15,3.5 36,3.5 | 46,4.3 72,4.3","RedBeetle SawBeaver AxeSpider","C1_7","Map","블러핀의 지시서"),
            new RoomRecipe("1-8","벌목장 외곽",24,"0,1 57,1 64,1.55 78,1.55 88,1 100,1","17,3.2 34,3.2 | 42,4.1 61,4.1","SawBeaver RedBeetle","C1_8","HiddenBird","숨어 있는 주민과 대화"),
            new RoomRecipe("1-9","블러핀의 작업장",21,"0,1 100,1","","Bluffin","C1_Boss",finish:"C1_AfterBoss",arena:true),
            new RoomRecipe("2-1","버섯의 숲 1",29,"0,1.2 25,1.2 40,2.05 53,1.45 66,2 100,2","8,3.5 25,3.5 | 55,4.25 72,4.25","Melti CapGuard Spout","C2_1","Lantern","포자 냄새"),
            new RoomRecipe("2-2","버섯의 숲 2",26,"0,1.25 31,1.25 43,.7 58,.7 72,1.7 100,1.7","24,3.45 47,3.45 | 64,3.95 84,3.95","CapGuard Melti DeepCap","C2_2","FrightenedMushroom","움직이지 않는 버섯"),
            new RoomRecipe("2-3","버섯의 숲 3",31,"0,.8 21,.8 34,1.6 45,1.6 | 50,1.65 80,1.65 90,2.1 100,2.1","14,3.2 42,3.2 | 50,4.1 74,4.1","Spout DeepCap Melti","C2_3","OilPipe","쇠파이프 기름 공급 장치"),
            new RoomRecipe("2-4","버섯의 숲 깊은 곳",25,"0,1.65 25,1.65 38,.75 58,.75 73,2.35 100,2.35","12,3.95 31,3.95 | 41,3.1 64,3.1","Spout CapGuard DeepCap","C2_4","Tracks","짓밟힌 버섯"),
            new RoomRecipe("2-5","문지기 공간",21,"0,1 100,1","","Sabel","C2_Mid",arena:true),
            new RoomRecipe("2-6","제한 구역 1",27,"0,2.2 22,2.2 35,1 59,1 72,1.65 100,1.65","5,4.3 20,4.3 | 45,3.3 70,3.3","General Ambush DeepCap","C2_6","Chain","쇠사슬의 기름"),
            new RoomRecipe("2-7","제한 구역 2",30,"0,1 45,1 | 50,1.4 66,1.4 82,2.35 100,2.35","8,3.2 27,3.2 | 30,4.7 49,4.7 | 63,3.75 84,3.75","Mutant Ambush General","C2_7","AcornCoin","피켓과 도토리 문양 동전"),
            new RoomRecipe("2-8","깊은 숲의 통행로",28,"0,1.5 30,1.5 50,.75 68,2 100,2","15,3.8 31,3.8 | 43,3.15 62,3.15 | 72,4.2 86,4.2","Ambush General Mutant","C2_8","Sign","두 공터로 향하는 표지"),
            new RoomRecipe("2-9","통행로의 갈림길",19,"0,1 40,1 60,1.65 100,1.65","22,3.2 37,3.2","",null),
            new RoomRecipe("2-10","포이즌의 공터",22,"0,1 100,1","","Poison","C2_BossPoison",finish:"C2_AfterPoison",arena:true),
            new RoomRecipe("3-1","암상인의 길 1",30,"0,1 22,1 34,2 42,2 55,.8 74,.8 85,1.6 100,1.6","11,3.2 30,3.2 | 54,3.1 75,3.1","Pouch Scout Porter","C3_1","Satchel","거래의 흔적"),
            new RoomRecipe("3-2","암상인의 길 2",29,"0,1.5 20,1.5 32,2.3 45,2.3 58,.7 72,.7 85,1.65 100,1.65","8,3.8 27,3.8 | 52,3.65 72,3.65","Scout Cloak Shade","C3_2","Wanted","수배 전단"),
            new RoomRecipe("3-3","암상인의 길 3",27,"0,1 27,1 40,1.9 52,1.9 | 58,1.3 81,1.3 100,2.2","18,3.4 40,3.4 | 70,3.7 92,3.7","Porter Cloak Pouch","C3_3","PriceList","빛바랜 등급별 가격표"),
            new RoomRecipe("3-4","단속의 골목",21,"0,.95 33,.95 46,.65 62,.65 79,.95 100,.95","","Tan","C3_Mid",finish:"C3_AfterMid",arena:true),
            new RoomRecipe("3-5","위험 구역",28,"0,2.1 24,2.1 34,.8 54,.8 68,1.8 100,1.8","15,4.55 31,4.55 | 44,3.2 68,3.2","Shade Cloak Porter","C3_5","Ledger","거래 장부와 사라진 명단"),
            new RoomRecipe("3-6","람카의 창고",22,"0,1 100,1","18,3.35 35,3.35 | 63,3.35 83,3.35","Ramka","C3_Boss",finish:"C3_AfterBoss",arena:true),
            new RoomRecipe("4-1","전초 구역",26,"0,1 31,1 40,1.65 65,1.65 79,1 100,1","10,3.25 29,3.25 | 54,4.05 75,4.05","Capst Scurro Driom","C4_1","Lantern","감시탑"),
            new RoomRecipe("4-2","감시 구역",20,"0,1 100,1","","Skara","C4_MidA",arena:true),
            new RoomRecipe("4-3","경계 구역",28,"0,1 30,1 36,1.85 57,1.85 | 62,1.65 84,1.65 100,1.1","18,3.2 36,3.2 | 56,4.05 79,4.05","Driom Timia Faro","C4_3","SingedLetter","불에 그을린 편지"),
            new RoomRecipe("4-4","간부 구역",21,"0,1 100,1","17,3.45 34,3.45 | 66,3.45 83,3.45","Doryama","C4_MidB",arena:true),
            new RoomRecipe("4-5","방비 구역",28,"0,1.5 25,1.5 34,.8 53,.8 72,1.8 100,1.8","10,3.9 28,3.9 | 42,3.25 63,3.25 | 73,4.1 89,4.1","Faro Scurro Timia Driom","C4_5","Shard","버려진 깍정이"),
            new RoomRecipe("4-6","라타토스크의 구역",24,"0,1 100,1","","Ratatoskr","C4_Boss",finish:"C4_AfterBoss",arena:true),
            new RoomRecipe("5-1","감금실",19,"0,1 100,1","","","C5_Prison","Captives","결박된 도토리들"),
            new RoomRecipe("5-2","비위 바위",23,"0,1.3 25,1.3 46,2.2 65,2.2 80,1.4 100,1.4","19,3.55 38,3.55","","C5_Rock","Relief","바위에 새겨진 부조"),
            new RoomRecipe("5-3","올무 계곡",26,"0,1 20,1 35,1.65 49,1.65 | 55,1.75 72,1.75 87,2.4 100,2.4","29,3.75 37,3.75 | 70,4.1 77,4.1","","C5_Ascent","Cloth","깍정이와 낡은 천"),
            new RoomRecipe("5-4","황혼 산 정상",23,"0,1 32,1 49,1.5 66,1.5 80,1 100,1","","","C5_Summit","Santorini","결박된 산토리니",arena:true)
        };
    }
}