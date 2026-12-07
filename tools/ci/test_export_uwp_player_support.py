from pathlib import Path
import tempfile
import unittest

from export_uwp_player_support import export, support_folders


class ExportUwpPlayerSupportTests(unittest.TestCase):
    def test_copies_only_referenced_folders(self):
        with tempfile.TemporaryDirectory() as directory:
            metro, output = Path(directory, 'MetroSupport'), Path(directory, 'out')
            for folder in support_folders('x64', 'Master') + [Path('Players', 'UAP', 'il2cpp', 'ARM64', 'Master')]:
                (metro / folder).mkdir(parents=True)
                (metro / folder / 'file.dll').write_text(str(folder))
            export(metro, output, 'x64', 'Master')
            self.assertTrue((output / 'Players/UAP/il2cpp/x64/Master/file.dll').is_file())
            self.assertTrue((output / 'External/AgilitySdk/x64/file.dll').is_file())
            self.assertTrue((output / 'External/DirectML/x64/file.dll').is_file())
            self.assertFalse((output / 'Players/UAP/il2cpp/ARM64').exists())

    def test_missing_folder_fails(self):
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaises(FileNotFoundError):
                export(Path(directory), Path(directory, 'out'), 'x64', 'Master')


if __name__ == '__main__':
    unittest.main()
