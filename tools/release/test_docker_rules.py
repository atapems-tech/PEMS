"""Tests of the rules of the Docker kit: python -m unittest discover -s tools/release"""
import unittest

import docker_rules as rules

COMPOSE = (rules.ROOT / rules.KIT / "compose.yml").read_text(encoding="utf-8")
IMAGE = (rules.ROOT / "Dockerfile").read_text(encoding="utf-8")


class DockerRulesTests(unittest.TestCase):
    def broken(self, text: str, old: str, new: str) -> str:
        self.assertIn(old, text)
        return text.replace(old, new, 1)

    def test_the_files_of_the_repository_keep_the_rules(self):
        self.assertEqual([], rules.finds_of())

    def test_each_rule_of_the_compose_file_is_noticed_when_it_is_broken(self):
        for old, new, find in (
            ('user: "1654:1654"', 'user: "0:0"', "pems-web: not root is missing"),
            ("    read_only: true\n", "", "pems-web: read only is missing"),
            ("cap_drop: [ALL]", "cap_drop: [NET_RAW]", "pems-web: no rights of root is missing"),
            ("no-new-privileges:true", "no-new-privileges:false", "pems-web: no new rights is missing"),
            ("- /tmp:size", "- /var/tmp:size", "pems-web: a place for small files is missing"),
            ("target: /data\n", "target: /app/data\n", "pems-web: data outside the container is missing"),
            ("target: /data/backups\n", "target: /backups\n", "pems-web: backups outside the container is missing"),
            ("        read_only: true\n", "", "pems-web: the machine of the licence is missing"),
            ('"127.0.0.1:${PEMS_PORT', '"${PEMS_PORT', "pems-web: port ${PEMS_PORT:-8080}:8080 is open to the network"),
            ("2022-CU28-GDR1-ubuntu-22.04", "2022-latest", "sqlserver: the image mcr.microsoft.com/mssql/server:2022-latest has no fixed version"),
            ("${SQL_SA_PASSWORD:?set it in .env}", "${SQL_SA_PASSWORD:-Example1}", "sqlserver: MSSQL_SA_PASSWORD has its value, or one in reserve, in the file"),
            ("    healthcheck:", "    x-check:", "sqlserver: has no health check"),
            ("    restart: unless-stopped  ", "    restart: no  ", "pems-web: does not start again by itself"),
            ("    stop_grace_period: 1m\n", "    privileged: true\n", "pems-web: is given privileged"),
        ):
            with self.subTest(find):
                self.assertEqual([find], rules.compose_finds(self.broken(COMPOSE, old, new)))

    def test_each_rule_of_the_image_is_noticed_when_it_is_broken(self):
        for old, new, find in (
            ("USER app\n", "", "image: runs as root"), ("USER app\n", "USER app\nUSER root\n", "image: runs as root"),
            ("HEALTHCHECK --interval", "LABEL a=", "image: has no health check"), ("aspnet:10.0", "aspnet:latest", "image: mcr.microsoft.com/dotnet/aspnet:latest has no fixed version"),
            ("COPY --from=build /app/publish .", "COPY . .", "image: takes files from outside the build stage"),
            ("ARG BUILD_DATE=", "ARG FEED_TOKEN=abc", "image: FEED_TOKEN has a value"),
        ):
            with self.subTest(find):
                self.assertEqual([find], rules.image_finds(self.broken(IMAGE, old, new)))

    def test_an_example_names_a_password_and_gives_none(self):
        self.assertEqual([], rules.example_finds("x", "# PASSWORD=why\nSQL_SA_PASSWORD=\nC='Server=a;Password=<yours>;T=1'"))
        self.assertEqual(["x: SQL_SA_PASSWORD holds a value", "x: C holds a value"], rules.example_finds("x", "SQL_SA_PASSWORD=Example1\nC='Password=Example1;T=1'"))


if __name__ == "__main__":
    unittest.main()
