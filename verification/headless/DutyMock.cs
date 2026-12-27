using System;
using System.Collections.Generic;
using ClassSidePocket.Services.Duty;

/// <summary>
/// 无头渲染用：伪造 DutyIsland 的值日表数据，注入 <see cref="DutyIslandBridge"/>，
/// 让 DutyCard 在没有 DutyIsland 的环境里也能渲染出「有数据」的效果。
/// 所有属性名与 DutyIsland 真实模型保持一致，反射桥读取路径完全等价。
/// </summary>
internal static class DutyMock
{
    public static object BuildService()
    {
        var today = new MockPlan { Name = "第 12 周值日" };
        Add(today, "擦黑板", 1, "张三");
        Add(today, "扫地", 2, "李四", "王五");
        Add(today, "倒垃圾", 1, "赵六");
        Add(today, "关门窗", 1); // 未排班

        var tomorrow = new MockPlan { Name = "第 13 周值日" };
        Add(tomorrow, "擦黑板", 1, "钱七");
        Add(tomorrow, "扫地", 2, "孙八", "周九");
        Add(tomorrow, "倒垃圾", 1, "吴十");

        var rolling = new MockRolling
        {
            RollIndex = 0,
            LastChangedDate = DateOnly.FromDateTime(DateTime.Now),
            RollDays = 1,
            RollOnUnopenDay = true,
            SkipWeekend = false
        };
        rolling.RollItems.Add(new MockRollItem { DutyPlan = today });
        rolling.RollItems.Add(new MockRollItem { DutyPlan = tomorrow });

        return new MockService
        {
            CurrentDutyPlan = today,
            Profile = new MockProfile { Rolling = rolling }
        };
    }

    private static void Add(MockPlan plan, string job, int count, params string[] workers)
    {
        var item = new MockPlanItem();
        foreach (var w in workers)
        {
            item.Workers.Add(new MockWorker { Name = w });
        }

        var guid = Guid.NewGuid();
        plan.Template.WorkerTemplateDictionary.Add(guid, new MockTemplateItem { Name = job, WorkerCount = count });
        plan.WorkerDictionary.Add(guid, item);
    }

    private sealed class MockService
    {
        public MockPlan CurrentDutyPlan { get; set; } = new();
        public MockProfile Profile { get; set; } = new();
    }

    private sealed class MockProfile
    {
        public MockRolling Rolling { get; set; } = new();
    }

    private sealed class MockRolling
    {
        public List<MockRollItem> RollItems { get; } = new();
        public int RollIndex { get; set; }
        public DateOnly LastChangedDate { get; set; }
        public int RollDays { get; set; } = 1;
        public bool RollOnUnopenDay { get; set; }
        public bool SkipWeekend { get; set; }
    }

    private sealed class MockRollItem
    {
        public bool HasDutyPlan { get; set; } = true;
        public MockPlan DutyPlan { get; set; } = new();
    }

    private sealed class MockPlan
    {
        public string Name { get; set; } = "";
        public MockTemplate Template { get; set; } = new();
        public Dictionary<Guid, MockPlanItem> WorkerDictionary { get; } = new();
    }

    private sealed class MockTemplate
    {
        public Dictionary<Guid, MockTemplateItem> WorkerTemplateDictionary { get; } = new();
    }

    private sealed class MockTemplateItem
    {
        public string Name { get; set; } = "";
        public int WorkerCount { get; set; } = 1;
    }

    private sealed class MockPlanItem
    {
        public List<MockWorker> Workers { get; } = new();
    }

    private sealed class MockWorker
    {
        public string Name { get; set; } = "";
    }
}
