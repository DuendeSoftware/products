// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal;

namespace Duende.Storage;

public sealed class StorageInstanceRouterDescribeInstancesTests
{
    private static readonly StorageInstanceId Named = StorageInstanceId.Create("named");
    private static readonly StorageInstanceId OtherNamed = StorageInstanceId.Create("other-named");
    private static readonly DataCategoryName CategoryA = DataCategoryName.Create("category-a");
    private static readonly DataCategoryName CategoryB = DataCategoryName.Create("category-b");

    [Fact]
    public void DescribeInstances_returns_empty_when_no_instance_registered()
    {
        var storageInstanceRouter = new StorageInstanceRouter();

        storageInstanceRouter.DescribeInstances().ShouldBeEmpty();
    }

    [Fact]
    public void DescribeInstances_returns_instances_in_registration_order()
    {
        var storageInstanceRouter = new StorageInstanceRouter();
        storageInstanceRouter.RegisterInstance(OtherNamed);
        storageInstanceRouter.SetEngineInfo(OtherNamed, "Sqlite", "1.0.0");
        storageInstanceRouter.RegisterInstance(Named);
        storageInstanceRouter.SetEngineInfo(Named, "Sqlite", "1.0.0");

        var result = storageInstanceRouter.DescribeInstances();

        result.Select(x => x.Id).ShouldBe([OtherNamed, Named]);
    }

    [Fact]
    public void DescribeInstances_reports_the_recorded_engine_and_engine_version()
    {
        var storageInstanceRouter = new StorageInstanceRouter();
        storageInstanceRouter.RegisterInstance(Named);
        storageInstanceRouter.SetEngineInfo(Named, "PostgreSql", "1.2.3");

        var instance = storageInstanceRouter.DescribeInstances().ShouldHaveSingleItem();

        instance.Engine.ShouldBe("PostgreSql");
        instance.EngineVersion.ShouldBe("1.2.3");
    }

    [Fact]
    public void DescribeInstances_lists_each_mapped_category_for_an_instance()
    {
        var storageInstanceRouter = new StorageInstanceRouter();
        storageInstanceRouter.RegisterInstance(Named);
        storageInstanceRouter.SetEngineInfo(Named, "Sqlite", "1.0.0");
        storageInstanceRouter.AddMapping(CategoryA, Named);
        storageInstanceRouter.AddMapping(CategoryB, Named);

        var instance = storageInstanceRouter.DescribeInstances().ShouldHaveSingleItem();

        instance.DataCategories.ShouldBe([CategoryA, CategoryB]);
    }

    [Fact]
    public void DescribeInstances_does_not_list_a_category_mapped_to_a_different_instance()
    {
        var storageInstanceRouter = new StorageInstanceRouter();
        storageInstanceRouter.RegisterInstance(Named);
        storageInstanceRouter.SetEngineInfo(Named, "Sqlite", "1.0.0");
        storageInstanceRouter.RegisterInstance(OtherNamed);
        storageInstanceRouter.SetEngineInfo(OtherNamed, "Sqlite", "1.0.0");
        storageInstanceRouter.AddMapping(CategoryA, OtherNamed);

        var namedDescription = storageInstanceRouter.DescribeInstances().Single(x => x.Id == Named);

        namedDescription.DataCategories.ShouldBeEmpty();
    }

    [Fact]
    public void DescribeInstances_does_not_describe_an_instance_a_category_is_mapped_to_when_it_was_never_registered()
    {
        var storageInstanceRouter = new StorageInstanceRouter();
        storageInstanceRouter.RegisterInstance(Named);
        storageInstanceRouter.SetEngineInfo(Named, "Sqlite", "1.0.0");
        storageInstanceRouter.AddMapping(CategoryA, OtherNamed);

        storageInstanceRouter.DescribeInstances().Select(x => x.Id).ShouldBe([Named]);
    }
}
