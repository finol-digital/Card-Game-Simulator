import unittest

from rider_inspections import describe, problems


def result(rule, level, line=3):
    return {'ruleId': rule, 'level': level, 'message': {'text': '100% wrong\nreally'},
            'locations': [{'physicalLocation': {'artifactLocation': {'uri': 'Assets/Scripts/A%20B.cs'},
                                                'region': {'startLine': line}}}]}


def sarif(*results):
    return {'runs': [{'results': list(results)}]}


class RiderInspectionTests(unittest.TestCase):
    def test_only_warnings_and_errors_count(self):
        found = problems(sarif(result('Hint', 'note'), result('Unused', 'warning'), result('CS0103', 'error', 1)))
        self.assertEqual([(line, rule) for _, line, rule, _ in found], [(1, 'CS0103'), (3, 'Unused')])

    def test_sonar_rules_and_duplicate_projects_are_ignored(self):
        found = problems(sarif(result('S1144', 'warning'), result('Unused', 'warning'), result('Unused', 'warning')))
        self.assertEqual(len(found), 1)

    def test_suggestions_alone_pass(self):
        self.assertEqual(problems(sarif(result('Hint', 'note'))), [])

    def test_an_empty_report_is_not_a_pass(self):
        report = sarif()
        with self.assertRaises(SystemExit):
            problems(report)

    def test_annotations_are_escaped(self):
        problem, = problems(sarif(result('Unused', 'warning')))
        self.assertEqual(describe(problem, True), '::error file=Assets/Scripts/A B.cs,line=3,title=Unused::'
                                                  'Assets/Scripts/A B.cs:3 100%25 wrong%0Areally')


if __name__ == '__main__':
    unittest.main()
