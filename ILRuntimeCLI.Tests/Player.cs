namespace Game
{
    public class Player
    {
        public static Player Instance = new Player();
        public static int Calls;
        public int HP = 41;
        public int Health => HP;
        public static Player Current => Instance;
        public static string Echo(string s, bool b) => b ? s : null;
        public static void Reset() { Calls = 0; }
        public static int Fail() => throw new System.Exception("intentional failure");
        public static int[] Items = { 10, 20 };
        public static Player Find(int id)
        {
            Calls++;
            return Instance;
        }

        public int Add(int a, int b) => a + b;
        public int GetHP() => HP;
        public static int MainThread() => System.Environment.CurrentManagedThreadId;

        public static void Tick()
        {
            Instance.Update();
        }

        public void Update()
        {
            int hp = HP;
            HP = hp + 1;
            HP = hp;
        }
    }
}
