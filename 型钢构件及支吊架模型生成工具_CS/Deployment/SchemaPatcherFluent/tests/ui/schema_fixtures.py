"""Schema 样本路径，供无界面测试和窗口测试共用。"""
import os

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
BACKUPS = os.path.abspath(os.path.join(ROOT, "..", "..", "..", "迁移备份"))
FIXTURES = {
    "OpenPlant_3D.01.08.ecschema.xml": os.path.join(
        BACKUPS, "耳轴Schema安装_20261015", "schema-backup",
        "OpenPlant_3D.01.08.ecschema.xml.6c32ea08e4cf4a209b3cef8382f0f48b.bak"),
    "OpenPlant_3D_Supplemental_Modeling.01.08.ecschema.xml": os.path.join(
        BACKUPS, "耳轴Schema安装_20261015", "schema-backup",
        "OpenPlant_3D_Supplemental_Modeling.01.08.ecschema.xml.0d8ba51294084301bd6cf420e4f2c67f.bak"),
    "OpenPlant_3D_Supplemental_Isometrics_Isoextractor.01.08.ecschema.xml": os.path.join(
        BACKUPS, "管夹引注按管架编号_20261014_085db60", "工作集Schema",
        "OpenPlant_3D_Supplemental_Isometrics_Isoextractor.01.08.ecschema.xml"
        ".20261014_224638_990.ba5f6d4d355a43d3948e46e2572d3023.bak"),
}
